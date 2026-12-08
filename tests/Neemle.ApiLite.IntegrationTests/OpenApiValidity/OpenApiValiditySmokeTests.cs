using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Integration")]
public sealed class OpenApiValiditySmokeTests
{
    private const string Declared =
        "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"T\",\"version\":\"1\"},\"paths\":{\"/a\":{\"get\":"
        + "{\"security\":[{\"bearer\":[]}],\"responses\":{\"200\":{\"description\":\"OK\"}}}}},"
        + "\"components\":{\"securitySchemes\":{\"bearer\":{\"type\":\"http\",\"scheme\":\"bearer\"}}}}";

    [Fact(DisplayName = "[UC-030] the shared validator runs in the integration project: it accepts a document "
                        + "that declares the scheme it names and refuses the same document without the scheme")]
    public void The_shared_validator_runs_here()
    {
        Assert.True(OpenApiValidator.Validate(Declared).IsValid);

        var undeclared = OpenApiValidator.Validate(Declared.Replace("\"securitySchemes\"", "\"schemas\""));

        var finding = Assert.Single(undeclared.Findings);
        Assert.Equal(OpenApiRules.UndeclaredScheme, finding.Rule);
    }
}
