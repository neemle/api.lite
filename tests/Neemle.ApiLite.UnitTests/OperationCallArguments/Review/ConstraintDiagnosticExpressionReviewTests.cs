using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 8")]
public sealed class ConstraintDiagnosticExpressionReviewTests
{
    [Fact]
    public void A_router_only_regex_is_reported_without_changing_its_meaning()
    {
        const string original = @"regex(^\D+$)";
        const string changed = @"regex(^\d+$)";
        const string route = @"named/{name:regex(^\D+$)}/{tag}";

        var parameter = RoutePatternFactory.Parse(route)
            .GetParameter("name");

        Assert.NotNull(parameter);

        var policy = Assert.Single(parameter.ParameterPolicies);

        Assert.Equal(original, policy.Content);

        Assert.True(Regex.IsMatch("ABC", @"^\D+$"));
        Assert.False(Regex.IsMatch("ABC", @"^\d+$"));
        Assert.False(Regex.IsMatch("123", @"^\D+$"));
        Assert.True(Regex.IsMatch("123", @"^\d+$"));

        var source = ArgumentHost.Source.Replace(
            "named/{name:required}/{tag}",
            @"named/{name:regex(^\\D+$)}/{tag}",
            StringComparison.Ordinal);

        Assert.NotEqual(ArgumentHost.Source, source);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        var diagnostic = Assert.Single(run.Diagnostics.Where(d =>
            d.Id == "APILITE069"
            && d.GetMessage().Contains(
                "RoutesController.Named",
                StringComparison.Ordinal)));

        Assert.DoesNotContain(OperationCallFixture.Files(run), name =>
            name.StartsWith(
                "RoutesController_Named_",
                StringComparison.Ordinal));

        var message = diagnostic.GetMessage();

        Assert.Contains(original, message, StringComparison.Ordinal);
        Assert.DoesNotContain(changed, message, StringComparison.Ordinal);
    }
}
