using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-61 (TL round 1, B1): the outputSchema of an [McpEnvelope] lists the members the codec writes, and the codec
// writes a property with a public getter only, so a property whose getter is internal or private is not published.
[Trait("Layer", "Unit")]
public sealed class McpEnvelopeNonPublicGetterTests
{
    private static JsonElement Schema(string members)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeGetter",
            "#nullable enable\nusing Neemle.ApiLite;\nnamespace Wire;\n"
            + "[McpEnvelope] public sealed class Env { public int Kept { get; init; } " + members + " }\n",
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Wire.Env")!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    [Theory(DisplayName = "a property whose getter is not public is not published and not required")]
    [InlineData("public int Inner { internal get; init; }")]
    [InlineData("public int Inner { private get; init; }")]
    [InlineData("public int Inner { protected get; init; }")]
    public void A_non_public_getter_is_not_published(string member)
    {
        var schema = Schema(member);

        Assert.Equal(["kept"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.False(schema.GetProperty("properties").TryGetProperty("inner", out _));
    }

    [Fact(DisplayName = "a property with a public getter is published and required")]
    public void A_public_getter_is_published()
    {
        var schema = Schema("public int Inner { get; init; }");

        Assert.Equal(["kept", "inner"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
    }
}
