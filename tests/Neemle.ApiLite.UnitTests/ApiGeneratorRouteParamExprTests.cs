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

    [Theory]
    [InlineData("tenantId")]
    [InlineData("scopeId")]
    public void Falls_back_to_the_route_value_when_the_hook_did_not_run_for_this_token(string paramName)
    {
        var expr = Render(EndpointEmit.RouteParam(paramName, "System.Guid"));
        Assert.Equal($"global::System.Guid.Parse(ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\")", expr);
    }

    [Fact]
    public void Unrelated_param_name_is_never_redirected_to_RequestFacts_even_if_a_hook_ran()
    {
        var expr = Render(EndpointEmit.RouteParam("id", "System.Guid"));
        Assert.Equal("global::System.Guid.Parse(ctx.Request.RouteValues[\"id\"]?.ToString() ?? \"\")", expr);
    }

    [Theory]
    [InlineData("tenantId")]
    [InlineData("scopeId")]
    public void Non_Guid_typed_param_keeps_the_plain_route_string_value(string paramName)
    {
        var expr = Render(EndpointEmit.RouteParam(paramName, "System.String"));
        Assert.Equal($"ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\"", expr);
    }
}
