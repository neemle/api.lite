// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
using System.Linq;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SecRouteFixtureValidityTests
{
    [Theory]
    [InlineData("{id:regex(^[0-9]{3}$)}")]
    [InlineData("{size=a{b}c}")]
    [InlineData("{tenantId=x{y}z}")]
    [InlineData("{*rest}/{**all}/{opt?}")]
    [InlineData("{a:regex(^{1}{tenantId}$)}")]
    public void Existing_fixtures_are_not_valid_framework_routes(string template)
    {
        Assert.NotEmpty(RouteTokenReader.Names(template));

        Assert.Throws<RoutePatternException>(() => RoutePatternFactory.Parse(template));
    }

    [Theory]
    [InlineData("{id:regex(^[0-9]{{3}}$)}", "id")]
    [InlineData("{size=a{{b}}c}", "size")]
    [InlineData("{tenantId=x{{y}}z}", "tenantId")]
    [InlineData("{**all}", "all")]
    [InlineData("things/{{tenantId}}/{id}", "id")]
    public void Valid_framework_routes_have_matching_tokens(string template, string expected)
    {
        var actual = RoutePatternFactory.Parse(template).Parameters.Select(p => p.Name).ToArray();

        Assert.Equal(expected, Assert.Single(actual));

        Assert.Equal(actual, RouteTokenReader.Names(template).ToArray());
    }
}
