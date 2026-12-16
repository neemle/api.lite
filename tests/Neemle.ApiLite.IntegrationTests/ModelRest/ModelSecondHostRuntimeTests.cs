using System.Reflection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ModelSecondHostRuntimeTests
{
    private const string Forbidden = "{\"error\":\"Forbidden\"}";

    private const string Controller = """
        [ApiController]
        public sealed class OrgController
        {
            private static Task<IResult> Seen(HttpContext ctx) => Task.FromResult(Results.Text(
                "ran:" + OrgFacts.Of(ctx).OrgId + ":" + OrgFacts.Of(ctx).ProjectId + ":" + OrgFacts.Of(ctx).JobId,
                "text/plain"));

            [Authorize] [Get("o/{orgId}")] public Task<IResult> Org(string orgId, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("p/{projectId}")] public Task<IResult> Project(int projectId, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("j/{jobId}")] public Task<IResult> Job(long jobId, HttpContext ctx) => Seen(ctx);
            [Authorize] [ProjectEdit] [Get("e/{projectId}")]
            public Task<IResult> Edit(int projectId, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [AuditPermissionDenial("entity", "read")] [Get("jp/{jobId}")]
            public Task<IResult> JobPermission(long jobId, HttpContext ctx) => Seen(ctx);
        }
        """;

    private static readonly Lazy<Assembly> Org = new(() => Build(
        "ModelRestOrg", ModelRestHosts.Usings + ModelRestHosts.SecondModels + ModelRestHosts.SecondTypes + Controller).Load());

    private static ModelRun Started(out object access)
    {
        var run = new ModelRun(Org.Value);
        access = run.Of("OrgAccess");
        return run;
    }

    [Fact(DisplayName = "a string-id root model is asked with the text of its route value and stamps it as text")]
    public async Task A_text_id_is_read_as_text()
    {
        var run = Started(out _);

        var answer = await run.Send("o/{orgId}", ["orgId", "acme"]);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("ran:acme::", answer.Text);
        Assert.Equal(["OrgReach:acme"], run.Calls("OrgAccess"));
    }

    [Fact(DisplayName = "an int-id child is asked with the parsed number and stamps its text parent")]
    public async Task An_int_id_child_stamps_its_parent()
    {
        var run = Started(out _);

        var answer = await run.Send("p/{projectId}", ["projectId", "7"]);

        Assert.Equal("ran:acme:7:", answer.Text);
        Assert.Equal(["ProjectReach:7", "OrgOfProject:7"], run.Calls("OrgAccess"));
    }

    [Fact(DisplayName = "a three-level chain reads every parent by the ParentOf of the level below and stamps all three")]
    public async Task A_long_id_grandchild_stamps_the_chain()
    {
        var run = Started(out var access);
        ModelRun.Set(access, "ProjectOf", 9);

        var answer = await run.Send("j/{jobId}", ["jobId", "5000000000"]);

        Assert.Equal("ran:acme:9:5000000000", answer.Text);
        Assert.Equal(["JobReach:5000000000", "ProjectOfJob:5000000000", "OrgOfProject:9"], run.Calls("OrgAccess"));
    }

    [Fact(DisplayName = "a gate of a model with a parent substitutes its Reach and still reads the parent")]
    public async Task A_gate_still_reads_the_parent()
    {
        var run = Started(out _);

        var answer = await run.Send("e/{projectId}", ["projectId", "7"]);

        Assert.Equal("ran:acme:7:", answer.Text);
        Assert.Equal(["ProjectEdit:7", "OrgOfProject:7"], run.Calls("OrgAccess"));
    }

    [Theory(DisplayName = "a parent that is not found refuses 403 and never runs the action")]
    [InlineData("p/{projectId}", "projectId", "7", "OrgOf")]
    [InlineData("j/{jobId}", "jobId", "8", "ProjectOf")]
    public async Task A_missing_parent_refuses(string route, string token, string value, string property)
    {
        var run = Started(out var access);
        ModelRun.Set(access, property, null);

        var answer = await run.Send(route, [token, value]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(Forbidden, answer.Text);
    }

    [Fact(DisplayName = "a permission on a deep route goes to the root of the chain and its denial is audited by name")]
    public async Task The_root_answers_the_permission_and_the_audit_binds_by_name()
    {
        var run = Started(out var access);
        ModelRun.Set(access, "Permitted", false);
        ModelRun.Set(access, "ProjectOf", 9);
        var audit = run.Of("OrgAudit");

        var answer = await run.Send("jp/{jobId}", ["jobId", "12"]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(Forbidden, answer.Text);
        Assert.Equal(
            ["JobReach:12", "ProjectOfJob:12", "OrgOfProject:9", "OrgPermission:acme:p.read"], run.Calls("OrgAccess"));
        Assert.Equal([$"{ModelRun.Uid}|entity|{Guid.Empty}|read|acme|9"], ModelRun.Rows(audit));
    }

    [Fact(DisplayName = "an id text that is not a number is answered 400 before any host question, as a bad Guid "
                        + "is (APIL-131 D7)")]
    public async Task A_malformed_number_never_reaches_the_host()
    {
        var run = Started(out _);

        var answer = await run.Send("p/{projectId}", ["projectId", "seven"]);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("{\"error\":\"route parameter 'projectId' must be a valid int\"}", answer.Text);
        Assert.Empty(run.Calls("OrgAccess"));
    }
}
