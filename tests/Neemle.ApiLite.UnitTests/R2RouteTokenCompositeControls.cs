// APIL-19 FULL round 2 (reviewer artifact)
using System.Linq;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class R2RouteTokenCompositeControls
{
    [Theory]
    [InlineData(
        "things/{id:regex(^a{{2}}:b$)}/pre-{tenantId}-post",
        "id,tenantId")]
    [InlineData(
        "things/{prefix}-{TENANTID:guid}.{scopeId?}",
        "prefix,TENANTID,scopeId")]
    [InlineData(
        "things/{prefix=alpha?beta:gamma=delta}/{scopeId}",
        "prefix,scopeId")]
    [InlineData(
        "things/{**scopeId:regex(^a:b$)}",
        "scopeId")]
    [InlineData(
        "things/{{literal}}-{tenantId}",
        "tenantId")]
    public void Composite_templates_match_the_framework(
        string template,
        string expected)
    {
        var framework = RoutePatternFactory
            .Parse(template)
            .Parameters
            .Select(parameter => parameter.Name)
            .ToArray();

        var actual = RouteTokenReader
            .Names(template)
            .ToArray();

        Assert.Equal(expected.Split(','), framework);
        Assert.Equal(framework, actual);
    }

    [Fact]
    public void Constraint_and_default_text_are_not_route_tokens()
    {
        const string template =
            "things/{id:regex(^tenantId:scopeId$)}" +
            "/{name=tenantId:scopeId=other}";

        var framework = RoutePatternFactory
            .Parse(template)
            .Parameters
            .Select(parameter => parameter.Name)
            .ToArray();

        var actual = RouteTokenReader
            .Names(template)
            .ToArray();

        Assert.Equal(new[] { "id", "name" }, framework);
        Assert.Equal(framework, actual);

        Assert.DoesNotContain("tenantId", actual);
        Assert.DoesNotContain("scopeId", actual);
    }
}
