using Neemle.Api.Lite.Generator;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class ApiGeneratorRouteParamExprTests
{
    [Fact]
    public void WorkspaceId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "workspaceId", "System.Guid", wsHookRan: true, pjHookRan: false);
        Assert.Equal("global::Neemle.Api.Lite.RequestFacts.Of(ctx).TenantId!.Value", expr);
    }

    [Fact]
    public void ProjectId_param_binds_from_RequestFacts_when_the_hook_ran()
    {
        var expr = ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "projectId", "System.Guid", wsHookRan: false, pjHookRan: true);
        Assert.Equal("global::Neemle.Api.Lite.RequestFacts.Of(ctx).ProjectId!.Value", expr);
    }

    [Theory]
    [InlineData("workspaceId", false, false)]
    [InlineData("workspaceId", false, true)]
    [InlineData("projectId", false, false)]
    [InlineData("projectId", true, false)]
    public void Falls_back_to_the_route_value_when_the_hook_did_not_run_for_this_token(string paramName, bool wsHookRan, bool pjHookRan)
    {
        var expr = ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.Guid", wsHookRan, pjHookRan);
        Assert.Equal($"global::System.Guid.Parse(ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\")", expr);
    }

    [Fact]
    public void Unrelated_param_name_is_never_redirected_to_RequestFacts_even_if_a_hook_ran()
    {
        var expr = ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, "id", "System.Guid", wsHookRan: false, pjHookRan: true);
        Assert.Equal("global::System.Guid.Parse(ctx.Request.RouteValues[\"id\"]?.ToString() ?? \"\")", expr);
    }

    [Theory]
    [InlineData("workspaceId", true, false)]
    [InlineData("projectId", false, true)]
    public void Non_Guid_typed_param_keeps_the_plain_route_string_value(string paramName, bool wsHookRan, bool pjHookRan)
    {
        var expr = ApiGenerator.RouteParamExpr(ApiLiteBindings.Default, paramName, "System.String", wsHookRan, pjHookRan);
        Assert.Equal($"ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\"", expr);
    }
}
