using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpRuntimeTests
{
    private const string Mask = "Mask = \"Masked\", " + ModelMcpRun.Tool;

    private static readonly Guid A = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid Parent = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private const string Tools = """
        [Authorize]
        public class MmTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("m.tenant", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "ws")]
            [McpTool("m.text", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Text(string ws) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b")]
            [McpTool("m.two", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Two(Guid a, Guid b) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "x")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "y")]
            [McpTool("m.twotext", Description = "d", {MASK})]
            public Task<Outcome<Thing>> TwoText(string x, string y) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "lists across all")]
            [McpTool("m.optional", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Optional(Guid? tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "ws", AbsentReason = "lists across all")]
            [McpTool("m.optionaltext", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OptionalText(string? ws = null) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId", AbsentReason = "lists across all")]
            [McpTool("m.optionalorg", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OptionalOrg(string? orgId = null) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "jobId", Arg = "jobId", AbsentReason = "lists across all")]
            [McpTool("m.optionaljob", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OptionalJob(string? jobId = null) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p", AbsentReason = "lists across all")]
            [McpTool("m.optionalproject", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OptionalProject(string? p = null) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("m.intp", Description = "d", {MASK})]
            public Task<Outcome<Thing>> IntP(string p) => Act.Run();

            [MmOwner]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("m.owner", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();

            [MmKeyed("billing")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("m.keyed", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Keyed(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("m.scope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("m.org", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Org(string orgId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
            [McpTool("m.project", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Project(int projectId) => Act.Run();

            [MmEdit]
            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("m.edit", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Edit(int p) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "jobId", Arg = "jobId")]
            [McpTool("m.job", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Job(string jobId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
            [McpTool("m.note", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Note(Guid noteId) => Act.Run();

            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("m.resolved", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Resolved(Guid id) => Act.Run();

            [McpAccess(McpAccessClass.Resolved, Model = "orgId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("m.resolvedorg", Description = "d", {MASK})]
            public Task<Outcome<Thing>> ResolvedOrg(Guid id) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "a user-level tool")]
            [McpTool("m.free", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Free() => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("m.perm", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Perm(Guid tenantId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("m.scopeperm", Description = "d", {MASK})]
            public Task<Outcome<Thing>> ScopePerm(Guid scopeId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("m.orgperm", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OrgPerm(string orgId) => Act.Run();
        }
        """;

    private const string Open = """
        public class OpenTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("m.public", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Public(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("m.publicresolved", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PublicResolved(Guid id) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(
            ModelMcpHosts.Source(Tools.Replace("{MASK}", Mask, StringComparison.Ordinal)), loaded: true));

    private static ModelMcpRun.Session Start()
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        session.Asked.Clear();
        return session;
    }

    private static string Arg(string name, object value) => $"{{\"{name}\":\"{value}\"}}";

    private static void Refused(McpSecurityHarness.Answer answer)
    {
        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
    }

    [Fact(DisplayName = "a Bound tool asks the model's Reach with the id parsed as the declared type, once, and runs "
        + "the action")]
    public void Bound_asks_reach_and_runs()
    {
        var session = Start();

        var answer = session.Call("m.tenant", Arg("tenantId", A));

        Assert.False(answer.IsError);
        Assert.Equal(1, session.Ran);
        Assert.Equal([$"CanAccessTenant:{A}"], session.Calls);
    }

    [Fact(DisplayName = "a refusal of Reach is the Forbidden tool error and the action never runs")]
    public void A_refused_reach_is_forbidden()
    {
        var session = Start();
        session.Denied.Add($"CanAccessTenant:{A}");

        Refused(session.Call("m.tenant", Arg("tenantId", A)));

        Assert.Equal(0, session.Ran);
    }

    [Theory(DisplayName = "an id text that is no id of the declared type, or the empty id, is a validation error "
        + "before anything is asked")]
    [InlineData("m.text", "ws", "not-a-guid", "guid")]
    [InlineData("m.text", "ws", "00000000-0000-0000-0000-000000000000", "guid")]
    [InlineData("m.job", "jobId", "12x", "long")]
    [InlineData("m.job", "jobId", "99999999999999999999", "long")]
    public void A_bad_id_is_refused_before_a_question(string tool, string name, string text, string type)
    {
        var session = Start();

        IdentifierRefusalTests.AssertInvalid(session.Call(tool, Arg(name, text)), $"{name} must be a valid {type}");

        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Theory(DisplayName = "a required string argument that carries the empty text is a validation error before "
        + "anything is asked, on a Guid, a text, an int and a long model")]
    [InlineData("m.org", "{\"orgId\":\"\"}", "orgId")]
    [InlineData("m.text", "{\"ws\":\"\"}", "ws")]
    [InlineData("m.job", "{\"jobId\":\"\"}", "jobId")]
    [InlineData("m.intp", "{\"p\":\"\"}", "p")]
    [InlineData("m.twotext", "{\"x\":\"11111111-1111-1111-1111-111111111111\",\"y\":\"\"}", "y")]
    public void A_required_empty_id_is_refused_before_a_question(string tool, string arguments, string name)
    {
        var session = Start();

        IdentifierRefusalTests.AssertInvalid(session.Call(tool, arguments), $"{name} must not be empty");

        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Theory(DisplayName = "an optional string argument that is absent asks nothing and the action runs, on a Guid "
        + "and a text model")]
    [InlineData("m.optionaltext", "{}")]
    [InlineData("m.optionalorg", "{}")]
    [InlineData("m.optionaltext", "{\"ws\":null}")]
    [InlineData("m.optionalorg", "{\"orgId\":null}")]
    public void An_optional_string_id_that_is_absent_asks_nothing(string tool, string arguments)
    {
        var session = Start();

        Assert.False(session.Call(tool, arguments).IsError);

        Assert.Empty(session.Calls);
        Assert.Equal(1, session.Ran);
    }

    [Theory(DisplayName = "an optional string argument that carries the empty text is a validation error before "
        + "anything is asked, on a Guid, a text, an int and a long model")]
    [InlineData("m.optionaltext", "{\"ws\":\"\"}", "ws")]
    [InlineData("m.optionalorg", "{\"orgId\":\"\"}", "orgId")]
    [InlineData("m.optionaljob", "{\"jobId\":\"\"}", "jobId")]
    [InlineData("m.optionalproject", "{\"p\":\"\"}", "p")]
    public void An_optional_string_id_that_is_empty_is_refused_before_a_question(
        string tool, string arguments, string name)
    {
        var session = Start();

        IdentifierRefusalTests.AssertInvalid(session.Call(tool, arguments), $"{name} must not be empty");

        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Theory(DisplayName = "an optional string argument that carries an id asks Reach with it, and a bad one is "
        + "refused before the question")]
    [InlineData(
        "m.optionaltext",
        "{\"ws\":\"11111111-1111-1111-1111-111111111111\"}",
        "CanAccessTenant:11111111-1111-1111-1111-111111111111",
        false)]
    [InlineData("m.optionalorg", "{\"orgId\":\"acme\"}", "OrgReach:acme", false)]
    [InlineData("m.optionaltext", "{\"ws\":\"not-a-guid\"}", "", true)]
    public void An_optional_string_id_that_is_present_is_asked(
        string tool, string arguments, string asked, bool refused)
    {
        var session = Start();

        var answer = session.Call(tool, arguments);

        if (refused) IdentifierRefusalTests.AssertInvalid(answer, "ws must be a valid guid");
        else Assert.False(answer.IsError);
        Assert.Equal(asked.Length == 0 ? [] : [asked], session.Calls);
    }

    [Fact(DisplayName = "a tool that names several ids of one model asks for each, and every one must hold")]
    public void Several_ids_of_one_model_all_hold()
    {
        var session = Start();
        Assert.False(session.Call("m.two", $"{{\"a\":\"{A}\",\"b\":\"{B}\"}}").IsError);
        Assert.Equal([$"CanAccessTenant:{A}", $"CanAccessTenant:{B}"], session.Calls);

        session = Start();
        session.Denied.Add($"CanAccessTenant:{B}");
        Refused(session.Call("m.two", $"{{\"a\":\"{A}\",\"b\":\"{B}\"}}"));
        Assert.Equal(0, session.Ran);
        Assert.Equal([$"CanAccessTenant:{A}", $"CanAccessTenant:{B}"], session.Calls);
    }

    [Fact(DisplayName = "a bad id later in the list refuses the call before the first question is asked")]
    public void Every_id_is_read_before_the_first_question()
    {
        var session = Start();

        IdentifierRefusalTests.AssertInvalid(
            session.Call("m.twotext", $"{{\"x\":\"{A}\",\"y\":\"not-an-id\"}}"), "y must be a valid guid");

        Assert.Empty(session.Calls);
    }

    [Fact(DisplayName = "an optional model argument that is absent asks nothing and the action runs")]
    public void An_absent_optional_id_asks_nothing()
    {
        var session = Start();

        Assert.False(session.Call("m.optional", "{}").IsError);

        Assert.Empty(session.Calls);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "a gate attribute of the host replaces the Reach question, and passes its string argument")]
    public void A_gate_replaces_reach()
    {
        var session = Start();
        Assert.False(session.Call("m.owner", Arg("tenantId", A)).IsError);
        Assert.Equal([$"TenantOwner:{A}"], session.Calls);

        session = Start();
        Assert.False(session.Call("m.keyed", Arg("tenantId", A)).IsError);
        Assert.Equal([$"TenantKeyed:billing:{A}"], session.Calls);

        session = Start();
        session.Denied.Add($"TenantOwner:{A}");
        Refused(session.Call("m.owner", Arg("tenantId", A)));
    }

    [Fact(DisplayName = "a model with a parent reads the parent after its own question, and a missing parent refuses")]
    public void The_parent_chain_is_read()
    {
        var session = Start();
        Assert.False(session.Call("m.scope", Arg("scopeId", A)).IsError);
        Assert.Equal([$"CanAccessScope:{A}", $"ScopeTenantId:{A}"], session.Calls);

        session = Start();
        session.Set("TenantOf", null);
        Refused(session.Call("m.scope", Arg("scopeId", A)));
        Assert.Equal(0, session.Ran);

        session = Start();
        Assert.False(session.Call("m.job", Arg("jobId", "5")).IsError);
        Assert.Equal(["JobReach:5", "ProjectOfJob:5", "OrgOfProject:7"], session.Calls);

        session = Start();
        session.Set("ProjectOf", null);
        Refused(session.Call("m.job", Arg("jobId", "5")));
    }

    [Fact(DisplayName = "a text, an int and a long id are asked with the id in the type the host declared")]
    public void Id_types_are_the_declared_ones()
    {
        var session = Start();
        Assert.False(session.Call("m.org", Arg("orgId", "acme")).IsError);
        Assert.Equal(["OrgReach:acme"], session.Calls);

        session = Start();
        Assert.False(session.Call("m.project", "{\"projectId\":7}").IsError);
        Assert.Equal(["ProjectReach:7", "OrgOfProject:7"], session.Calls);

        session = Start();
        Assert.False(session.Call("m.edit", "{\"p\":7}").IsError);
        Assert.Equal(["ProjectEdit:7", "OrgOfProject:7"], session.Calls);
    }

    [Fact(DisplayName = "a model that declares no Reach asks no question, and the action runs")]
    public void A_model_without_reach_asks_nothing()
    {
        var session = Start();

        Assert.False(session.Call("m.note", Arg("noteId", A)).IsError);

        Assert.Empty(session.Calls);
    }

    [Fact(DisplayName = "a Resolved tool calls the model's Resolve with the kind and the id text, then asks Reach "
        + "about what it returned")]
    public void Resolved_calls_resolve_then_reach()
    {
        var session = Start();
        var other = Guid.NewGuid();
        session.Set("TenantResolved", other);

        Assert.False(session.Call("m.resolved", Arg("id", A)).IsError);

        Assert.Equal([$"TenantResolve:parcel:{A}", $"CanAccessTenant:{other}"], session.Calls);
    }

    [Fact(DisplayName = "an id the Resolve returned is held to the same question as a Bound one: a refused Reach "
        + "refuses")]
    public void A_resolved_id_is_asked()
    {
        var session = Start();
        session.Denied.Add($"CanAccessTenant:{Parent}");

        Refused(session.Call("m.resolved", Arg("id", A)));

        Assert.Equal([$"TenantResolve:parcel:{A}", $"CanAccessTenant:{Parent}"], session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "a Resolve that finds nothing refuses Forbidden and nothing else is asked")]
    public void An_unresolved_id_is_forbidden()
    {
        var session = Start();
        session.Set("TenantResolved", null);

        Refused(session.Call("m.resolved", Arg("id", A)));

        Assert.Equal([$"TenantResolve:parcel:{A}"], session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "a Resolved id of a text model is carried as the text the host returned")]
    public void A_resolved_text_id()
    {
        var session = Start();
        Assert.False(session.Call("m.resolvedorg", Arg("id", A)).IsError);
        Assert.Equal([$"OrgResolve:parcel:{A}", "OrgReach:acme"], session.Calls);

        session = Start();
        session.Set("OrgResolved", null);
        Refused(session.Call("m.resolvedorg", Arg("id", A)));
    }

    [Fact(DisplayName = "an Unscoped tool is asked no model question")]
    public void Unscoped_asks_nothing()
    {
        var session = Start();

        Assert.False(session.Call("m.free", "{}").IsError);

        Assert.Empty(session.Calls);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-199] a Bound or Resolved tool that authenticates nobody is refused and gets no "
        + "wrapper, so no caller reaches it without Reach")]
    public void A_public_tool_with_a_model_is_refused()
    {
        var built = ModelMcpRun.Compile(ModelMcpHosts.Source(Open.Replace("{MASK}", Mask, StringComparison.Ordinal)));

        Assert.Equal(["APILITE063"], ModelMcpRun.Ids(built));
        Assert.Equal(2, built.Diagnostics.Count(d => d.Id == "APILITE063"));
        foreach (var tool in new[] { "m.public", "m.publicresolved" })
            Assert.DoesNotContain(McpToolGenerator.MethodName(tool) + "(", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a call whose caller is no user is Unauthorized before any id is read")]
    public void No_user_is_unauthorized_first()
    {
        var session = Start();

        var answer = session.Call("m.tenant", Arg("tenantId", A), anonymous: true);

        Assert.True(answer.IsError);
        Assert.Equal("Unauthorized", answer.Text);
        Assert.Empty(session.Calls);
    }

    [Fact(DisplayName = "[APIL-199] a permission of a root with no Permission member is the plain question, after the "
        + "model's own access question")]
    public void The_permission_of_a_root_without_a_member_is_plain()
    {
        var session = Start();
        Assert.False(session.Call("m.perm", Arg("tenantId", A)).IsError);
        Assert.Equal(["items.write|"], session.Asked);
        Assert.Contains($"CanAccessTenant:{A}", session.Calls);

        session = Start();
        Assert.False(session.Call("m.scopeperm", Arg("scopeId", A)).IsError);
        Assert.Equal(["items.write|"], session.Asked);
        Assert.Contains($"CanAccessScope:{A}", session.Calls);

        session = Start();
        Assert.False(session.Call("m.orgperm", Arg("orgId", "acme")).IsError);
        Assert.Equal(["items.write|"], session.Asked);
    }

    [Fact(DisplayName = "a refused Reach never reaches the permission")]
    public void A_refused_reach_asks_no_permission()
    {
        var session = Start();
        session.Denied.Add($"CanAccessTenant:{A}");

        Refused(session.Call("m.perm", Arg("tenantId", A)));

        Assert.Empty(session.Asked);
    }
}
