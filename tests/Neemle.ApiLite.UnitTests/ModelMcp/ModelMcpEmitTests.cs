using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpEmitTests
{
    private const string Tools = """
        [Authorize]
        public class EmitTools
        {
            [RequirePermission("p")]
            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("e.ordered", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Ordered(Guid id, Guid scopeId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b")]
            [McpTool("e.two", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Two(Guid a, Guid b) => Act.Run();

            [MmKeyed("billing")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("e.keyed", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Keyed(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("e.plain", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Plain(Guid tenantId) => Act.Run();
        }

        public class PublicTools
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("e.public", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Public(Guid tenantId) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal))));

    private const string IdParse = @"global::System\.Guid\.TryParse\((?!__pat\.UserId)";

    private static string Wrapper(string tool) =>
        System.Text.RegularExpressions.Regex.Replace(ModelMcpRun.Wrapper(Shared.Value, tool), @"\s+", "");

    private static int At(string text, string part, int from = 0)
    {
        var index = text.IndexOf(part, from, StringComparison.Ordinal);
        Assert.True(index >= 0, "not emitted: " + part + " in " + text);
        return index;
    }

    [Fact(DisplayName = "the wrapper refuses in the order authenticate, resolve, read every id, ask, read the "
        + "parent, admission stage, permission")]
    public void The_gates_run_in_order()
    {
        var text = Wrapper("e.ordered");

        var unauthorized = At(text, "\"Unauthorized\"");
        var resolve = At(text, ".TenantResolve(\"parcel\",");
        var parse = System.Text.RegularExpressions.Regex.Match(text, IdParse).Index;
        var reach = At(text, ".CanAccessTenant(__uid,");
        var scope = At(text, ".CanAccessScope(__uid,");
        var parent = At(text, ".ScopeTenantId(");
        var stage = At(text, ".AdmitAsync(");
        var permission = At(text, ".HasPermissionAsync(");
        Assert.True(unauthorized < resolve && resolve < parse && parse < reach && reach < scope && scope < parent
            && parent < stage && stage < permission, text);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(text, @"\.CanAccess(Tenant|Scope)\("));
    }

    [Fact(DisplayName = "a tool that names several ids of one model asks about each of them")]
    public void Every_id_of_a_model_is_asked()
    {
        var text = Wrapper("e.two");

        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(text, @"\.CanAccessTenant\(__uid,"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(text, IdParse));
    }

    [Fact(DisplayName = "a host gate replaces the Reach question and carries its string argument")]
    public void A_gate_replaces_reach()
    {
        var text = Wrapper("e.keyed");

        Assert.Contains(".TenantKeyed(__uid,__m0.Value,\"billing\")", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CanAccessTenant", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refused id and an empty id are the Forbidden tool error, an unresolved id too")]
    public void The_refusals_are_the_forbidden_tool_error()
    {
        var text = Wrapper("e.ordered");

        Assert.Contains("==global::System.Guid.Empty", text, StringComparison.Ordinal);
        Assert.True(System.Text.RegularExpressions.Regex.Count(text, "Forbidden") >= 4, text);
    }

    [Fact(DisplayName = "a tool that authenticates nobody reads no id and asks no question")]
    public void A_public_tool_asks_nothing()
    {
        var text = Wrapper("e.public");

        Assert.DoesNotContain("TryParse(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MmAccess", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a plain Bound tool asks the model's Reach once and calls no host AdmitTenancy")]
    public void A_plain_tool_asks_reach_once()
    {
        var text = Wrapper("e.plain");

        Assert.Single(text.Split(".CanAccessTenant(", StringSplitOptions.None).Skip(1));
        Assert.DoesNotContain("AdmitTenancy", text, StringComparison.Ordinal);
    }
}
