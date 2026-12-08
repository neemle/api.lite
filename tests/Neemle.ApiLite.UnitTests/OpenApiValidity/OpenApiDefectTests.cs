using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Unit")]
public sealed class OpenApiDefectTests
{
    public static TheoryData<string, string, string, string> Rows => OpenApiDefectFixtures.Rows;

    [Theory(DisplayName = "[UC-030] the validator refuses an invalid document with one finding that names "
                          + "the JSON path and the OpenAPI 3.0.3 section")]
    [MemberData(nameof(Rows))]
    public void A_defect_is_refused_with_its_path(string name, string json, string rule, string path)
    {
        var validation = OpenApiValidator.Validate(json);

        var finding = Assert.Single(validation.Findings);
        Assert.Equal((rule, path), (finding.Rule, finding.Path));
        Assert.False(validation.IsValid, name);
        Assert.StartsWith(path + ": ", Assert.Single(validation.Errors), StringComparison.Ordinal);
        Assert.EndsWith("[" + OpenApiRules.Section(rule) + "]", validation.Errors[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-030] every rule of the validator has a defect row that refuses a document by it")]
    public void Every_rule_has_a_defect_row()
    {
        var covered = Rows.Select(row => (string)row[2]).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(OpenApiRules.All.Order(StringComparer.Ordinal), covered.Order(StringComparer.Ordinal));
    }
}
