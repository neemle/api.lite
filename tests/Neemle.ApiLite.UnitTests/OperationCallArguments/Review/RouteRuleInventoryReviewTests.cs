using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 2")]
public sealed class RouteRuleInventoryReviewTests
{
    [Fact]
    public void The_inventory_exercises_an_application_rule_on_a_route_argument()
    {
        var compilation = ArgumentRun.Generated().Output;
        var controllers = new[]
        {
            "RoutesController",
            "QueriesController",
            "LimitsController",
            "CallersController",
            "GuardedController"
        };

        var constrained = controllers
            .SelectMany(name => ApiGenerator.ReadController(
                    compilation.GetTypeByMetadataName("Shop." + name)!)
                .Actions.SelectMany(action => action.Params
                    .Where(p => p.Kind == "route"
                        && p.Doc is { HasCheckedConstraint: true })
                    .Select(p => (Action: name + "_" + action.Name, Parameter: p))))
            .ToArray();

        Assert.NotEmpty(constrained);

        foreach (var item in constrained)
        {
            var valid = ArgumentCases.Of(item.Action);
            var probes = ArgumentProbes.Of(valid, item.Parameter).ToArray();

            Assert.Contains(probes, probe =>
                probe.Rule is "Minimum" or "Maximum" or "MinLength"
                    or "MaxLength" or "Values" or "Format");
        }
    }
}
