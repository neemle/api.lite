using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionDemoTests
{
    private const string MergeBaseHash = "44517b301dbbe6bd42c108aec815de5c1ded641c6568dae6fc2f40e1e1ba826e";

    private const string Item = "/api/v1/items/{id}";

    private static string Escaped(string value) => value.Replace("\"", "\\\"", StringComparison.Ordinal);

    [Fact(DisplayName = "[UC-030] [APIL-133 AC1] the demo's generated OpenAPI source differs from the merge base only "
                        + "in the security value and the 401 response of its protected operation, and in the required "
                        + "members of its request bodies")]
    public void Only_security_and_responses_changed()
    {
        var source = DemoBuild.Demo.Generated["ApiLite.OpenApi.g.cs"];

        var reverted = source
            .Replace(Escaped(Marker), Escaped(Alias), StringComparison.Ordinal)
            .Replace(""",\"401\":{\"description\":\"Unauthorized\"}""", "", StringComparison.Ordinal)
            .Replace(""",\"required\":[\"name\",\"quantity\"]""", "", StringComparison.Ordinal)
            .Replace(""",\"required\":[\"key\",\"kind\"]""", "", StringComparison.Ordinal);

        Assert.Equal(MergeBaseHash, DemoBuild.Hash(reverted));
    }

    [Fact(DisplayName = "[UC-030] [APIL-133 AC7] the document of /openapi-fields.json declares bearer, requires it of "
                        + "the protected operation and passes the validator")]
    public void The_composed_demo_document_is_valid()
    {
        var demo = DemoBuild.Demo.Assembly;
        var registry = Activator.CreateInstance(demo.GetType("ApiLiteDemo.FieldRegistry", true)!);
        var compose = demo.GetType("ApiLiteDemo.FieldsOpenApi", true)!.GetMethod("Document")!;

        var validation = OpenApiValidator.Validate((string)compose.Invoke(null, [registry])!);

        Assert.Empty(validation.Findings);
        Assert.Equal(["bearer"], validation.SecurityOf("delete", Item).SelectMany(r => r.Schemes.Keys));
    }
}
