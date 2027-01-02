using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 3")]
public sealed class OptionalConstraintCompatibilityReviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Routes_that_disagree_on_an_empty_optional_number_are_refused(
        bool constrainedFirst)
    {
        IRouteConstraint constraint =
            new OptionalRouteConstraint(new IntRouteConstraint());

        Assert.False(constraint.Match(
            new DefaultHttpContext(),
            null!,
            "number",
            new RouteValueDictionary { ["number"] = "" },
            RouteDirection.IncomingRequest));

        var routes = constrainedFirst
            ? "[Get(\"current/{number:int?}\")] [Put(\"legacy/{number?}\")]"
            : "[Get(\"legacy/{number?}\")] [Put(\"current/{number:int?}\")]";

        var source = ArgumentHost.Source.Replace(
            "[Get(\"maybe/{number:int?}\")]",
            routes,
            StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "APILITE069"
            && d.GetMessage().Contains("Maybe", StringComparison.Ordinal)
            && d.GetMessage().Contains("differently", StringComparison.Ordinal));

        Assert.DoesNotContain(OperationCallFixture.Files(run), name =>
            name.StartsWith("RoutesController_Maybe_", StringComparison.Ordinal));
    }
}
