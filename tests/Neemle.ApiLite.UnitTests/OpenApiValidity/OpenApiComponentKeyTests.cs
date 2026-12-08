using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Unit")]
public sealed class OpenApiComponentKeyTests
{
    [Theory(DisplayName = "[UC-030] a component key outside ^[a-zA-Z0-9\\.\\-_]+$ is refused, naming the key's path")]
    [InlineData("a b")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("Größe")]
    public void A_key_outside_the_pattern_is_refused(string key)
    {
        var validation = OpenApiValidator.Validate(OpenApiDocs.SchemaKey(key));

        var finding = Assert.Single(validation.Findings);
        Assert.Equal(OpenApiRules.ComponentKey, finding.Rule);
        Assert.Equal("$.components.schemas['" + key + "']", finding.Path);
    }

    [Theory(DisplayName = "[UC-030] a component key of letters, digits, underscore, dot and hyphen is accepted")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    [InlineData("a-b")]
    [InlineData("Thing1")]
    public void A_key_inside_the_pattern_is_accepted(string key)
    {
        var validation = OpenApiValidator.Validate(OpenApiDocs.SchemaKey(key));

        Assert.True(validation.IsValid, string.Join(" | ", validation.Errors));
    }
}
