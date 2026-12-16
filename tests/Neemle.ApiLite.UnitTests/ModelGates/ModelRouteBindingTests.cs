using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelRouteBindingTests
{
    private const string Members = """
        [Authorize] [Get("t/{tenantId}")] public Task<IResult> T(Guid tenantId) => null!;
        [Authorize] [Get("s/{scopeId}")] public Task<IResult> S(Guid scopeId) => null!;
        [Authorize] [Get("o/{orgId}")] public Task<IResult> O(Guid orgId) => null!;
        """;

    private const string Facts = "global::Neemle.ApiLite.RequestFacts.Of(ctx)";

    private const string Parse = "global::System.Guid.TryParse(ctx.Request.RouteValues[\"";

    private static string Generated(string declarations)
    {
        var run = GateHost.Run(Members, "", declarations);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return run.Text("ApiLite.Endpoints.g.cs");
    }

    private static string Models(params string[] tokens) => string.Concat(tokens.Select(t =>
        $"[assembly: ApiLiteModel(\"{t}\", typeof(Guid), typeof(GateAccess))]\n"));

    [Fact(DisplayName = "a Guid route parameter named as a declared token binds from the host facts member of the "
                        + "token; a parameter named as an undeclared token is read from the route like any other")]
    public void A_declared_token_binds_from_the_facts()
    {
        var text = Generated(Models("tenantId", "scopeId")
            + "[assembly: ApiLiteFacts(typeof(Neemle.ApiLite.RequestFacts))]\n");

        Assert.Contains("var tenantId = " + Facts + ".TenantId!.Value;", text);
        Assert.Contains("var scopeId = " + Facts + ".ScopeId!.Value;", text);
        Assert.Contains("var __rv_orgId = " + Parse + "orgId\"]", text);
    }

    [Fact(DisplayName = "a token the host did not declare binds nothing: the route value is parsed and no hook runs")]
    public void An_undeclared_token_binds_nothing()
    {
        var text = Generated(Models("scopeId") + "[assembly: ApiLiteFacts(typeof(Neemle.ApiLite.RequestFacts))]\n");

        Assert.Contains("var __rv_tenantId = " + Parse + "tenantId\"]", text);
        Assert.Contains("var scopeId = " + Facts + ".ScopeId!.Value;", text);
        Assert.DoesNotContain("CanAccessTenant", text);
    }

    [Fact(DisplayName = "a parameter whose type is not the declared id type of its token is read from the route")]
    public void A_parameter_of_another_type_is_read_from_the_route()
    {
        var text = Generated(
            "[assembly: ApiLiteModel(\"tenantId\", typeof(string), typeof(GateAccess))]\n"
            + "[assembly: ApiLiteModel(\"scopeId\", typeof(int), typeof(GateAccess))]\n");

        Assert.Contains("var __rv_tenantId = " + Parse + "tenantId\"]", text);
        Assert.Contains("var __rv_scopeId = " + Parse + "scopeId\"]", text);
    }

    [Fact(DisplayName = "a declared token with no hook is read from the route")]
    public void A_declared_token_with_no_hook_is_read_from_the_route()
    {
        var text = Generated(Models("orgId"));

        Assert.Contains("var __rv_orgId = " + Parse + "orgId\"]", text);
        Assert.DoesNotContain(Facts, text);
    }
}
