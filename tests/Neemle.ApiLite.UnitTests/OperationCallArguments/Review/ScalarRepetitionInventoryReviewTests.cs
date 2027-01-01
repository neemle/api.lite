using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 5")]
public sealed class ScalarRepetitionInventoryReviewTests
{
    [Theory]
    [InlineData("i")]
    [InlineData("l")]
    [InlineData("d")]
    [InlineData("f")]
    [InlineData("m")]
    public async Task The_repetition_probe_survives_ordinary_numeric_parsing(
        string name)
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop.QueriesController");

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Numbers");

        var parameter = action.Params.Single(p => p.Name == name);

        Assert.Equal("query", parameter.Kind);
        Assert.True(parameter.QueryRequired);

        var valid = ArgumentCases.Of("QueriesController_Numbers");
        var original = valid.Values.Single(v => v.Name == name).Value;

        var repeated = valid.Set(name, original, "");
        var grouped = repeated.Grouped(StringComparer.Ordinal);
        var values = grouped[name];

        Assert.Equal(2, values.Count);
        Assert.Equal(original, values.ToString());

        var single = valid.Set(name, values.ToString());

        var accepted = await ArgumentRun.Rest(single);
        var rest = await ArgumentRun.Rest(repeated);
        var call = await ArgumentRun.Call(repeated);

        Assert.Equal(CallStatus.Ok, accepted.Status);
        Assert.NotNull(accepted.Arguments);
        Assert.Equal(CallStatus.BadRequest, rest.Status);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Null(call.Arguments);

        var probes = ArgumentProbes.Of(valid, parameter)
            .Where(probe => probe.Rule == "repeated")
            .Select(probe => probe.Request.Grouped(
                StringComparer.Ordinal)[name])
            .ToArray();

        Assert.NotEmpty(probes);

        var independentlyRefused = false;

        foreach (StringValues probe in probes)
        {
            if (probe.Count <= 1)
                continue;

            var composed = valid.Set(name, probe.ToString());
            var parsed = await ArgumentRun.Rest(composed);

            if (parsed.Status == CallStatus.Ok)
            {
                independentlyRefused = true;
                break;
            }
        }

        Assert.True(
            independentlyRefused,
            "No repetition probe for '" + name
            + "' survives the ordinary scalar parser.");
    }
}
