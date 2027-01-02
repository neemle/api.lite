using System.Globalization;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 2")]
public sealed class DateCompletenessInventoryReviewTests
{
    [Theory]
    [InlineData("RoutesController")]
    [InlineData("QueriesController")]
    public void The_dateonly_completeness_probe_survives_ordinary_parsing(
        string controllerName)
    {
        var compilation = ArgumentRun.Generated().Output;
        var controller = compilation.GetTypeByMetadataName(
            "Shop." + controllerName);
        Assert.NotNull(controller);

        var action = ApiGenerator.ReadController(controller).Actions
            .Single(a => a.Name == "Others");
        var parameter = action.Params.Single(p => p.Name == "day");
        var valid = ArgumentCases.Of(controllerName + "_Others");
        var probes = ArgumentProbes.Of(valid, parameter)
            .Where(p => p.Rule == "dated")
            .Select(p => p.Request.Values.Single(v => v.Name == "day").Value)
            .ToArray();

        Assert.NotEmpty(probes);
        Assert.Contains(probes, text =>
            System.DateOnly.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _)
            && !ApiParamChecks.StatesDate(text));
    }
}
