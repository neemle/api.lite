using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallRouteTests
{
    [Theory(DisplayName = "[APIL-240 AC2] a route token is required, defaulted and constrained as ASP.NET Core "
        + "reads it")]
    [InlineData("a/{id}")]
    [InlineData("a/{id?}")]
    [InlineData("a/{id:int}")]
    [InlineData("a/{id:int?}")]
    [InlineData("a/{page:int=7}/{lang=en}")]
    [InlineData("a/{*path}")]
    [InlineData("a/{**path}")]
    [InlineData("a/{*path=b/c}")]
    [InlineData("a/{when=a:b}")]
    [InlineData("a/{t:regex(^a=b$)}")]
    [InlineData("a/{n:int:min(1)}/x/{s:length(2,3)=ab}")]
    [InlineData("a/{prefix}-{name:alpha}.{ext?}")]
    [InlineData("a/{{literal}}/{id}")]
    [InlineData("a/{**path:required}")]
    [InlineData("a/{**id:int}")]
    public void A_token_is_read_as_routing_reads_it(string template)
    {
        var routed = RoutePatternFactory.Parse(template).Parameters
            .Select(p => Told(
                p.Name, Needed(p), p.Default as string,
                p.ParameterPolicies.Select(x => x.Content!)));

        var read = OperationCallRoute.All(template)
            .Select(x => Told(x.Name, x.Required, x.Default, x.Constraints));

        Assert.Equal(routed, read);
    }

    [Theory(DisplayName = "[APIL-240] a brace that opens no parameter names none")]
    [InlineData("a/{")]
    [InlineData("a/{}")]
    public void A_broken_brace_names_nothing(string template) =>
        Assert.Empty(OperationCallRoute.All(template));

    private static bool Needed(RoutePatternParameterPart part) =>
        !part.IsOptional && part.Default is null
        && (!part.IsCatchAll || part.ParameterPolicies.Count > 0);

    private static string Told(string name, bool required, string? fallback, IEnumerable<string?> constraints) =>
        name + " " + required + " " + (fallback ?? "none") + " " + string.Join(";", constraints);
}
