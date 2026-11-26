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
    public void WorkspaceId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "workspaceId", "System.Guid", wsHookRan: true, pjHookRan: false));
        Assert.Equal("global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId!.Value", expr);
    }

    [Fact]
    public void ProjectId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "projectId", "System.Guid", wsHookRan: false, pjHookRan: true));
        Assert.Equal("global::Neemle.ApiLite.RequestFacts.Of(ctx).ProjectId!.Value", expr);
    }

    [Theory]
    [InlineData("workspaceId", false, false)]
    [InlineData("workspaceId", false, true)]
    [InlineData("projectId", false, false)]
    [InlineData("projectId", true, false)]
    public void Falls_back_to_the_route_value_when_the_hook_did_not_run_for_this_token(string paramName, bool wsHookRan, bool pjHookRan)
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.Guid", wsHookRan, pjHookRan));
        Assert.Equal($"global::System.Guid.Parse(ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\")", expr);
    }

    [Fact]
    public void Unrelated_param_name_is_never_redirected_to_RequestFacts_even_if_a_hook_ran()
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "id", "System.Guid", wsHookRan: false, pjHookRan: true));
        Assert.Equal("global::System.Guid.Parse(ctx.Request.RouteValues[\"id\"]?.ToString() ?? \"\")", expr);
    }

    [Theory]
    [InlineData("workspaceId", true, false)]
    [InlineData("projectId", false, true)]
    public void Non_Guid_typed_param_keeps_the_plain_route_string_value(string paramName, bool wsHookRan, bool pjHookRan)
    {
        var expr = Render(ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.String", wsHookRan, pjHookRan));
        Assert.Equal($"ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\"", expr);
    }
}
