using System.Linq;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 3")]
public sealed class CollectionTraversalInventoryReviewTests
{
    [Fact]
    public async Task The_inventory_requires_validation_after_a_valid_first_element()
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop.LimitsController");

        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Many");

        var parameter = action.Params.Single(p => p.Name == "many");

        Assert.Equal("multi", parameter.QueryType);
        Assert.NotNull(parameter.Doc);
        Assert.False(parameter.Doc.Single);

        var valid = ArgumentCases.Of("LimitsController_Many");
        var broken = valid.Set("many", "x", "y");

        var rest = await ArgumentRun.Rest(broken);
        var call = await ArgumentRun.Call(broken);

        Assert.Equal(CallStatus.BadRequest, rest.Status);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Null(call.Arguments);

        var probes = ArgumentProbes.Of(valid, parameter)
            .Where(p => p.Rule == "Values")
            .Select(p => p.Request.Values
                .Where(v => v.Name == "many")
                .Select(v => v.Value)
                .ToArray())
            .ToArray();

        Assert.Contains(probes, values =>
            values.Length >= 2
            && values[0] == "x"
            && values.Skip(1).Any(value => value != "x"));
    }
}
