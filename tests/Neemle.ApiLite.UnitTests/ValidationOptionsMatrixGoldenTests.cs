using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;
using ListGolden = Neemle.ApiLite.Tests.ValidationMcpToolsListGoldenTests;
using OpenApiGolden = Neemle.ApiLite.Tests.ValidationOpenApiGoldenTests;

namespace Neemle.ApiLite.Tests;

// APIL-154 AC 1 (iv): the first/false cell, both properties set, is byte for byte what APIL-83, APIL-119 and APIL-121
// pinned before the rules and the two properties existed.
[Trait("Layer", "Unit")]
public sealed class ValidationOptionsMatrixGoldenTests
{
    private static BuildProperties FirstAndOff() => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteValidationErrors"] = "first",
        ["build_property.ApiLitePublishValidation"] = "false",
    });

    private static string Pinned(string name) => (string)typeof(ValidationGoldenBytesTests)
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    [Fact(DisplayName = "[UC-025] the validator class of the first/false cell is the golden bytes of the four rules")]
    public void The_validators_are_unchanged()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "ValidationGolden", Pinned("Fixture"),
                GeneratorCompileHarness.PlatformReferencesWith([typeof(ApiControllerAttribute).Assembly.Location])),
            FirstAndOff(), new ValidationGenerator());

        Assert.Empty(run.Diagnostics);
        Assert.Equal(Pinned("Golden"), run.Text("ApiLite.Validators.g.cs"));
    }

    [Fact(DisplayName = "[UC-026] the OpenAPI document of the first/false cell is the golden bytes")]
    public void The_document_is_unchanged() =>
        Assert.Equal(
            OpenApiGolden.Head
            + OpenApiGolden.Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer"},"extra":{"$ref":"#/components/schemas/Note"}
                """)
            + OpenApiGolden.Tail,
            OpenApiGolden.Document("", FirstAndOff()));

    [Fact(DisplayName = "[UC-026] tools/list of the first/false cell is the golden bytes")]
    public void The_list_is_unchanged() =>
        Assert.Equal(
            ListGolden.Head
            + ListGolden.Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer","description":"how many"}
                """)
            + ListGolden.Tail,
            ListGolden.Listed("", FirstAndOff()));
}
