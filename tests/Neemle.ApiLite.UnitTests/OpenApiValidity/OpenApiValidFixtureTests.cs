using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Unit")]
public sealed class OpenApiValidFixtureTests
{
    public static TheoryData<string, string, string> Rows => OpenApiValidFixtures.Rows;

    [Theory(DisplayName = "[UC-030] the validator accepts a valid document of each security scheme type, "
                          + "each fixture citing its OpenAPI 3.0.3 section")]
    [MemberData(nameof(Rows))]
    public void A_valid_document_is_accepted(string name, string citation, string json)
    {
        var validation = OpenApiValidator.Validate(json);

        Assert.True(validation.IsValid, name + ": " + string.Join(" | ", validation.Errors));
        Assert.StartsWith("OpenAPI 3.0.3 4.7.", citation, StringComparison.Ordinal);
    }
}
