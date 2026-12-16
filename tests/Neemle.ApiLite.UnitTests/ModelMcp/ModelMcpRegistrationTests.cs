using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpRegistrationTests
{
    private const string Tools = """
        [Authorize]
        public class RegTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("r.reach", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Reach(Guid tenantId) => Act.Run();
        }
        """;

    private const string Quiet = """
        [Authorize]
        public class RegTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
            [McpTool("r.note", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Note(Guid noteId) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "user level")]
            [McpTool("r.free", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Free() => Act.Run();
        }
        """;

    private const string Public = """
        public class RegTools
        {
            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("r.resolve", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Resolve(Guid id) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("r.open", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Open(Guid tenantId) => Act.Run();
        }
        """;

    private const string Chain = """
        [Authorize]
        public class RegTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("r.scope", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Scope(Guid scopeId) => Act.Run();
        }
        """;

    private static string Registration(string tools) =>
        System.Text.RegularExpressions.Regex.Replace(
            ModelMcpRun.Compile(
                ModelMcpHosts.Source(tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)))
                .RegistrationText, @"\s+", " ");

    [Fact(DisplayName = "a tool that asks a model's Reach names that model's host service as a start-up requirement, "
        + "and no runtime access type")]
    public void The_declared_service_is_required()
    {
        var text = Registration(Tools);

        Assert.Contains("typeof(global::MmAccess)", text, StringComparison.Ordinal);
        Assert.Contains("RegTools.Reach (MCP tool r.reach)", text, StringComparison.Ordinal);
        Assert.Contains("IAuthenticator", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ITenantAccess", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a model that asks nothing and an Unscoped tool name no host service")]
    public void A_model_that_asks_nothing_requires_nothing()
    {
        var text = Registration(Quiet);

        Assert.DoesNotContain("MmAccess", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved tool that authenticates nobody still requires the service that resolves, a Bound "
        + "one does not")]
    public void Resolve_runs_for_every_tool()
    {
        var text = Registration(Public);

        Assert.Contains("RegTools.Resolve (MCP tool r.resolve)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(MCP tool r.open)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("r.open", RequiresAuthenticationOf(text), StringComparison.Ordinal);
        Assert.DoesNotContain("IAuthenticator", text, StringComparison.Ordinal);
    }

    private static string RequiresAuthenticationOf(string registration)
    {
        const string member = "RequiresAuthentication(";
        var at = registration.IndexOf(member, StringComparison.Ordinal);
        Assert.True(at >= 0, "the generated host declares no " + member);
        return registration[at..registration.IndexOf(';', at)];
    }

    [Fact(DisplayName = "a model with a parent requires the service of the model that reads the parent")]
    public void A_parent_chain_requires_its_services()
    {
        Assert.Contains("RegTools.Scope (MCP tool r.scope)", Registration(Chain), StringComparison.Ordinal);
    }
}
