using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Unit")]
public sealed class OpenApiSecurityReadTests
{
    private const string TwoSchemes =
        "{\"securitySchemes\":{\"jwt\":{\"type\":\"http\",\"scheme\":\"bearer\"},"
        + "\"pat\":{\"type\":\"apiKey\",\"in\":\"header\",\"name\":\"X-Pat\"}}}";

    [Fact(DisplayName = "[UC-030] a security array of two single-key objects reads as two alternatives")]
    public void Alternatives_read_as_two_requirements()
    {
        var validation = OpenApiValidator.Validate(OpenApiDocs.Doc(TwoSchemes, "[{\"jwt\":[]},{\"pat\":[]}]"));

        Assert.True(validation.IsValid, string.Join(" | ", validation.Errors));
        var requirements = validation.SecurityOf("get", "/things");
        Assert.Equal(2, requirements.Count);
        Assert.Equal(["jwt"], requirements[0].Schemes.Keys);
        Assert.Equal(["pat"], requirements[1].Schemes.Keys);
    }

    [Fact(DisplayName = "[UC-030] one security object with two keys reads as one requirement of both schemes together")]
    public void A_conjunction_reads_as_one_requirement()
    {
        var validation = OpenApiValidator.Validate(OpenApiDocs.Doc(TwoSchemes, "[{\"jwt\":[],\"pat\":[]}]"));

        Assert.True(validation.IsValid, string.Join(" | ", validation.Errors));
        var requirement = Assert.Single(validation.SecurityOf("get", "/things"));
        Assert.Equal(["jwt", "pat"], requirement.Schemes.Keys.Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "[UC-030] an operation without security reads the root security, and a scope list is kept")]
    public void The_root_security_is_the_default_and_scopes_are_kept()
    {
        var flows = "{\"clientCredentials\":{\"tokenUrl\":\"https://id.example/t\",\"scopes\":{\"a\":\"a\"}}}";
        var json = OpenApiDocs.Head + "\"security\":[{\"oauth\":[\"a\",\"b\"]}],\"paths\":{\"/things\":{\"get\":"
            + "{\"responses\":" + OpenApiDocs.Ok + "}}},\"components\":" + OpenApiDocs.OAuth(flows) + "}";
        var validation = OpenApiValidator.Validate(json);

        Assert.True(validation.IsValid, string.Join(" | ", validation.Errors));
        var requirement = Assert.Single(validation.SecurityOf("get", "/things"));
        Assert.Equal(["a", "b"], requirement.Schemes["oauth"]);
    }

    [Fact(DisplayName = "[UC-030] asking for an operation the document does not have fails loudly")]
    public void An_unknown_operation_is_an_error()
    {
        var validation = OpenApiValidator.Validate(OpenApiDocs.Doc("{}"));

        Assert.Throws<KeyNotFoundException>(() => validation.SecurityOf("post", "/things"));
    }
}
