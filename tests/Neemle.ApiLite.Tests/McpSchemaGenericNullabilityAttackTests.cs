using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63 attack: two closed generics that differ only in the nullable annotation of a type argument are one symbol
// under SymbolEqualityComparer.Default, so they share one $defs body, written from whichever is met first.
[Trait("Layer", "Unit")]
public sealed class McpSchemaGenericNullabilityAttackTests
{
    private static JsonElement Document(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaGenericNullability",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe.Root")!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    private static JsonElement Resolve(JsonElement root, JsonElement node) =>
        node.TryGetProperty("$ref", out var r)
            ? root.GetProperty("$defs").GetProperty(r.GetString()!["#/$defs/".Length..])
            : node;

    [Theory(DisplayName = "Box<Addr?> and Box<Addr> each publish the nullability of their own argument")]
    [InlineData("Box<Addr?> A, Box<Addr> B, Addr C")]
    [InlineData("Box<Addr> B, Box<Addr?> A, Addr C")]
    public void Each_closed_generic_keeps_the_nullability_of_its_argument(string properties)
    {
        var root = Document($"[McpEnvelope] public sealed record Root({properties});\n"
            + "public sealed record Box<T>(T Value, T Other);\n"
            + "public sealed record Addr(string Street);\n");

        var props = root.GetProperty("properties");
        var a = Resolve(root, props.GetProperty("a")).GetProperty("properties").GetProperty("value");
        var b = Resolve(root, props.GetProperty("b")).GetProperty("properties").GetProperty("value");
        Assert.Equal("[\"object\",\"null\"]", a.GetProperty("type").GetRawText());
        Assert.Equal("\"object\"", b.GetProperty("type").GetRawText());
    }
}
