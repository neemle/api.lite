using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpDeclarationTests
{
    private const string Mask = "Mask = \"Masked\", " + ModelMcpRun.Tool;

    private const string Plain = """
        [Authorize]
        public class LvTools
        {
            [McpTool("lv.plain", Description = "plain", {MASK})]
            public Task<Outcome<Thing>> Plain() => Act.Run();
        }
        """;

    private const string Unscoped = """
        public class FreeTools
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "a public ping")]
            [McpTool("free.ping", Description = "ping", {MASK})]
            public Task<Outcome<Thing>> Ping() => Act.Run();
        }
        """;

    private const string Mixed = """
        [Authorize]
        public class MixedTools
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "an earlier declaration")]
            [McpTool("mixed.declared", Description = "declared", {MASK})]
            public Task<Outcome<Thing>> Declared() => Act.Run();

            [McpTool("mixed.plain", Description = "plain", {MASK})]
            public Task<Outcome<Thing>> Plain() => Act.Run();
        }
        """;

    private const string Quiet = """
        [Authorize]
        public class QuietTools
        {
            [McpTool("quiet.ping", Description = "ping", {MASK})]
            public Task<Outcome<Thing>> Ping() => Act.Run();

            [McpTool("quiet.tenant", Description = "an argument that names a tenant is a plain argument here", {MASK})]
            public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();
        }
        """;

    private const string Probing = """
        public partial class MmHost : McpHost
        {
            protected override Task<string?> AdmitTenancy(
                IServiceProvider services, string rpcId, Guid userId, McpTenancyClass scope, string? tenantArg,
                string? scopeArg, string? kind, string? idValue)
            {
                Act.Ran += 1000;
                return Task.FromResult<string?>(null);
            }
        }
        """;

    private const string Bare = """
        public partial class MmHost
        {
            public Task Audit(
                McpCaller pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
        }
        """;

    private static string With(string tools) => tools.Replace("{MASK}", Mask, StringComparison.Ordinal);

    [Fact(DisplayName = "a host that declares a model refuses an [McpTool] with no [McpAccess], by name, with the "
        + "neutral text")]
    public void A_declaring_host_refuses_an_undeclared_tool()
    {
        var built = ModelMcpRun.Compile(ModelMcpHosts.Source(With(Plain)));

        Assert.Equal(
            "Mm.LvTools.Plain ([McpTool(\"lv.plain\")]): the tool carries no access declaration. Declare Bound, "
            + "Resolved or Unscoped; an unclassified tool is refused, never defaulted.",
            ModelMcpRun.Message(built, "APILITE022"));
        Assert.DoesNotContain("lv.plain", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Unscoped tool of a declaring host is emitted and is asked no model question")]
    public void An_unscoped_tool_asks_no_model_question()
    {
        var built = ModelMcpRun.Compile(ModelMcpHosts.Source(With(Unscoped)));

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var wrapper = ModelMcpRun.Wrapper(built, "free.ping");
        Assert.DoesNotContain("MmAccess", wrapper, StringComparison.Ordinal);
        Assert.DoesNotContain("AdmitTenancy", wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a declaring host never calls AdmitTenancy: the host's override is not asked")]
    public void A_declaring_host_does_not_call_admit_tenancy()
    {
        var built = ModelMcpRun.Compile(
            ModelMcpHosts.Source(With(Unscoped), Probing), loaded: true);
        var session = new ModelMcpRun.Session(built);
        session.Ran = 0;

        Assert.False(session.Call("free.ping", "{}").IsError);

        Assert.Equal(1, session.Ran);
        Assert.DoesNotContain("AdmitTenancy", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host with no model and no declaration builds clean, calls no AdmitTenancy and answers")]
    public void A_host_with_no_model_builds_clean_and_answers()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(With(Quiet), Probing), loaded: true);
        var session = new ModelMcpRun.Session(built);
        session.Ran = 0;

        var answer = session.Call("quiet.tenant", $"{{\"tenantId\":\"{Guid.NewGuid()}\"}}");

        Assert.False(answer.IsError);
        Assert.Equal(1, session.Ran);
        Assert.DoesNotContain("AdmitTenancy", built.Tools, StringComparison.Ordinal);
        Assert.DoesNotContain("ITenantAccess", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host with no model needs no AdmitTenancy member on its host class")]
    public void A_host_with_no_model_needs_no_admit_tenancy_member()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(With(Quiet), Bare));

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("QuietPingTool", built.Tools, StringComparison.Ordinal);
    }

    private static string Mis(string attributes) =>
        With("public class MisTools\n{\n" + attributes + "\n[McpTool(\"mis.x\", Description = \"x\", {MASK})]\n"
            + "public Task<Outcome<Thing>> X(Guid id) => Act.Run();\n}\n");

    [Theory(DisplayName = "[McpAccess] of class Bound or Resolved on a host that declares no model is refused "
        + "APILITE026, and the tool is not emitted")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")]")]
    [InlineData("[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, "
        + "IdArg = \"id\")]")]
    [InlineData("[McpTenancy(McpTenancyClass.TenantFree, Reason = \"r\")]"
        + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")]")]
    public void An_access_declaration_on_a_host_with_no_model_is_refused(string attributes)
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(Mis(attributes)));

        Assert.Equal(
            "Mm.MisTools.X ([McpTool(\"mis.x\")]): Model 'tenantId' is not a declared model (declared: none)",
            ModelMcpRun.Message(built, "APILITE026"));
        Assert.DoesNotContain("mis.x", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[McpAccess] of class Bound that names no model on a host that declares no model is refused "
        + "APILITE026 with the empty name")]
    public void An_access_declaration_that_names_no_model_is_refused_on_a_host_with_no_model()
    {
        var built = ModelMcpRun.Compile(
            ModelMcpRun.Free(Mis("[McpAccess(McpAccessClass.Bound, Arg = \"id\")]")));

        Assert.Equal(
            "Mm.MisTools.X ([McpTool(\"mis.x\")]): Model '' is not a declared model (declared: none)",
            ModelMcpRun.Message(built, "APILITE026"));
    }

    [Fact(DisplayName = "[McpAccess] of class Unscoped on a host that declares no model builds clean and is emitted")]
    public void An_unscoped_declaration_on_a_host_with_no_model_builds_clean()
    {
        var built = ModelMcpRun.Compile(
            ModelMcpRun.Free(Mis("[McpAccess(McpAccessClass.Unscoped, Reason = \"a public ping\")]")));

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("MisXTool", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host that still writes [McpTenancy] on one tool holds every tool to a declaration, as "
        + "before")]
    public void An_earlier_declaration_keeps_its_rules_for_the_whole_host()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(With(Mixed)));

        Assert.Equal(
            "Mm.MixedTools.Plain ([McpTool(\"mixed.plain\")]): the tool carries no access declaration. Declare "
            + "Bound, Resolved or Unscoped; an unclassified tool is refused, never defaulted.",
            ModelMcpRun.Message(built, "APILITE022"));
        Assert.Contains("MixedDeclaredTool", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host that still writes [McpTenancy] must declare AdmitTenancy; a declaring host and a "
        + "host with no model need not")]
    public void The_earlier_declaration_still_requires_admit_tenancy()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(With(Mixed.Replace(
            "[McpTool(\"mixed.plain\"",
            "[McpTenancy(McpTenancyClass.TenantFree, Reason = \"x\")][McpTool(\"mixed.plain\"",
            StringComparison.Ordinal)), Bare));

        Assert.Contains("AdmitTenancy", ModelMcpRun.Message(built, "APILITE007"), StringComparison.Ordinal);
    }
}
