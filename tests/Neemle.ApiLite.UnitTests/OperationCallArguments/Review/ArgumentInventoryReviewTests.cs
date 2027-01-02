using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 1")]
public sealed class ArgumentInventoryReviewTests
{
    [Fact]
    public void The_model_inventory_probes_padding_independently_of_parsing()
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop.QueriesController");
        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Numbers");
        var parameter = action.Params.Single(p => p.Name == "i");
        var valid = ArgumentCases.Of("QueriesController_Numbers");
        var probes = ArgumentProbes.Of(valid, parameter).ToArray();

        Assert.Contains(probes, probe =>
            probe.Request.Values.Any(pair =>
                pair.Name == "i" && pair.Value == " 5"));
    }
}
