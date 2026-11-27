using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorRouteParamExprTests
{
    private static string Render(Neemle.CSharpComposer.Model.CsExpression expression)
    {
        var line = Cs.Document().Class("C").Method(Cs.Type<object>(), "M").Body(Cs.Return(expression)).End().End().Render()
            .Split('\n').Single(l => l.TrimStart().StartsWith("return ", StringComparison.Ordinal)).Trim();
        return line["return ".Length..^1];
    }

    [Fact]
    public void TenantId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "tenantId", "System.Guid", tenantHookRan: true, scopeHookRan: false));
        Assert.Equal("global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId!.Value", expr);
    }

    [Fact]
    public void ScopeId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "scopeId", "System.Guid", tenantHookRan: false, scopeHookRan: true));
        Assert.Equal("global::Neemle.ApiLite.RequestFacts.Of(ctx).ScopeId!.Value", expr);
    }

    [Theory]
    [InlineData("tenantId", false, false)]
    [InlineData("tenantId", false, true)]
    [InlineData("scopeId", false, false)]
    [InlineData("scopeId", true, false)]
    public void Falls_back_to_the_route_value_when_the_hook_did_not_run_for_this_token(string paramName, bool tenantHookRan, bool scopeHookRan)
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.Guid", tenantHookRan, scopeHookRan));
        Assert.Equal($"global::System.Guid.Parse(ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\")", expr);
    }

    [Fact]
    public void Unrelated_param_name_is_never_redirected_to_RequestFacts_even_if_a_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "id", "System.Guid", tenantHookRan: false, scopeHookRan: true));
        Assert.Equal("global::System.Guid.Parse(ctx.Request.RouteValues[\"id\"]?.ToString() ?? \"\")", expr);
    }

    [Theory]
    [InlineData("tenantId", true, false)]
    [InlineData("scopeId", false, true)]
    public void Non_Guid_typed_param_keeps_the_plain_route_string_value(string paramName, bool tenantHookRan, bool scopeHookRan)
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.String", tenantHookRan, scopeHookRan));
        Assert.Equal($"ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\"", expr);
    }
}
