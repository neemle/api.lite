using System.Linq;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 4")]
public sealed class OptionalConstraintGuardInventoryReviewTests
{
    [Theory]
    [InlineData("Numbers", "l")]
    [InlineData("Texts", "reference")]
    [InlineData("Texts", "day")]
    public async Task The_inventory_exercises_the_absent_branch_of_an_optional_constraint(
        string actionName,
        string parameterName)
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop.LimitsController");

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == actionName);

        var parameter = action.Params
            .Single(p => p.Name == parameterName);

        Assert.Equal("query", parameter.Kind);
        Assert.False(parameter.QueryRequired);
        Assert.NotNull(parameter.Doc);
        Assert.True(parameter.Doc.HasCheckedConstraint);
        Assert.NotEqual("multi", parameter.QueryType);

        var valid = ArgumentCases.Of(
            "LimitsController_" + actionName);

        Assert.Contains(valid.Values, v => v.Name == parameterName);

        var omitted = valid.Without(parameterName);

        var rest = await ArgumentRun.Rest(omitted);
        var call = await ArgumentRun.Call(omitted);

        Assert.Equal(CallStatus.Ok, rest.Status);
        Assert.Equal(CallStatus.Ok, call.Status);
        Assert.NotNull(rest.Arguments);
        Assert.Equal(rest.Arguments, call.Arguments);
        Assert.Contains("null", call.Arguments!);

        var probes = ArgumentProbes.Of(valid, parameter).ToArray();

        Assert.Contains(probes, probe =>
            !probe.Request.Values.Any(v => v.Name == parameterName));
    }
}
