using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class GatedSkipRequirementTests
{
    private const string Declarations = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(OrgHost), Reach = nameof(OrgHost.Reach))]
        [assembly: ApiLiteModel("projectId", typeof(Guid), typeof(ProjectHost), Reach = nameof(ProjectHost.Reach),
            Parent = "orgId", ParentOf = nameof(ProjectHost.OrgOf))]
        [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(JobHost), Reach = nameof(JobHost.Reach),
            Parent = "projectId", ParentOf = nameof(JobHost.ProjectOf))]
        [assembly: ApiLiteGate(typeof(JobEditAttribute), Model = "jobId", Method = nameof(JobHost.Edit))]

        """;

    private const string Types = """
        public sealed class JobEditAttribute : Attribute { }

        public sealed class OrgHost
        {
            public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
        }

        public sealed class ProjectHost
        {
            public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> OrgOf(Guid id) => Task.FromResult<Guid?>(id);
        }

        public sealed class JobHost
        {
            public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> Edit(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> ProjectOf(Guid id) => Task.FromResult<Guid?>(id);
        }

        """;

    private const string Skipped = """
        [Authorize]
        [ApiController("skipped", SkipResourceGates = true)]
        public class SkippedJobs
        {
            [JobEdit]
            [McpAccess(McpAccessClass.Bound, Model = "jobId", Arg = "jobId")]
            [McpTool("j.edit", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Edit(Guid jobId) => Act.Run();
        }
        """;

    [Fact(DisplayName = "[APIL-199] a gated tool of a skip controller over three levels requires, at start-up, the "
        + "services that read its parents")]
    public void The_middle_parent_reader_is_required()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Source(
            Skipped.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal), Declarations, Types));

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("typeof(global::JobHost)", built.RegistrationText, StringComparison.Ordinal);
        Assert.Contains("typeof(global::ProjectHost)", built.RegistrationText, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(global::OrgHost)", built.RegistrationText, StringComparison.Ordinal);
    }
}
