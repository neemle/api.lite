using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 6")]
public sealed class OptionalParserPresenceInventoryReviewTests
{
    [Theory]
    [InlineData("QueriesController", "Later", "l")]
    [InlineData("QueriesController", "Later", "d")]
    [InlineData("QueriesController", "Later", "f")]
    [InlineData("QueriesController", "Later", "m")]
    [InlineData("QueriesController", "Later", "when")]
    [InlineData("QueriesController", "Optional", "i")]
    [InlineData("QueriesController", "Optional", "g")]
    [InlineData("QueriesController", "Optional", "b")]
    [InlineData("QueriesController", "Defaulted", "day")]
    [InlineData("RoutesController", "Maybe", "number")]
    [InlineData("RoutesController", "Priced", "price")]
    public async Task The_inventory_exercises_omission_at_the_optional_parser(
        string controllerName,
        string actionName,
        string parameterName)
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop." + controllerName);

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == actionName);

        var parameter = action.Params
            .Single(p => p.Name == parameterName);

        Assert.False(parameter.QueryRequired);
        Assert.True(parameter.Kind is "query" or "route");
        Assert.True(parameter.QueryType is not (null or "string" or "multi"));
        Assert.False(parameter.Doc is { HasCheckedConstraint: true });

        if (parameter.Kind == "route")
        {
            var token = RoutePatternFactory.Parse(action.Route)
                .GetParameter(parameterName);

            Assert.NotNull(token);
            Assert.True(token.IsOptional);
            Assert.Null(token.Default);
        }

        var valid = ArgumentCases.Of(controllerName + "_" + actionName);

        Assert.Contains(valid.Values, v => v.Name == parameterName);

        var omitted = valid.Without(parameterName);
        var malformed = valid.Set(parameterName, "not-a-value");

        var absentRest = await ArgumentRun.Rest(omitted);
        var absentCall = await ArgumentRun.Call(omitted);
        var malformedRest = await ArgumentRun.Rest(malformed);
        var malformedCall = await ArgumentRun.Call(malformed);

        Assert.Equal(CallStatus.Ok, absentRest.Status);
        Assert.Equal(CallStatus.Ok, absentCall.Status);
        Assert.NotNull(absentRest.Arguments);
        Assert.Equal(absentRest.Arguments, absentCall.Arguments);
        Assert.Contains("null", absentCall.Arguments!);

        Assert.Equal(CallStatus.BadRequest, malformedRest.Status);
        Assert.Equal(CallStatus.BadRequest, malformedCall.Status);
        Assert.Equal(malformedRest.Text, malformedCall.Text);
        Assert.Null(malformedCall.Arguments);

        var probes = ArgumentProbes.Of(valid, parameter).ToArray();

        Assert.Contains(probes, probe =>
            probe.Rule == "omitted"
            && probe.Request.Values.SequenceEqual(omitted.Values));
    }
}
