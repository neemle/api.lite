using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63: two records whose names agree once a character a JSON pointer would have to escape is replaced (Box<int>
// and a record Box_int_) are two definitions under two keys, the second numbered, and every reference resolves to
// the definition of its own record.
[Trait("Layer", "Unit")]
public sealed class McpSchemaDefinitionCollisionTests
{
    private static JsonElement Document(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaDefinitionCollision",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe.Root")!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    [Theory(DisplayName = "records whose names collide get keys in the order they are met, and each reference "
                          + "resolves to its own record")]
    [InlineData("Box<int> A, Box<int> B, Box_int_ C, Box_int_ D", "a")]
    [InlineData("Box_int_ C, Box_int_ D, Box<int> A, Box<int> B", "c")]
    public void Colliding_names_are_numbered_in_visit_order(string properties, string metFirst)
    {
        var root = Document($"[McpEnvelope] public sealed record Root({properties});\n"
            + "public sealed record Box<T>(Tip Generic, Tip Again, T Value);\n"
            + "public sealed record Box_int_(Tip Plain, Tip Again);\n"
            + "public sealed record Tip(string Text);\n");

        var defs = root.GetProperty("$defs");
        var keys = defs.EnumerateObject().Select(d => d.Name).Order().ToArray();
        Assert.Equal(new[] { "Probe.Box_int_", "Probe.Box_int__2" }, keys);
        var met = root.GetProperty("properties").GetProperty(metFirst).GetProperty("$ref").GetString();
        Assert.Equal("#/$defs/Probe.Box_int_", met);
        foreach (var property in root.GetProperty("properties").EnumerateObject())
        {
            var key = property.Value.GetProperty("$ref").GetString()!["#/$defs/".Length..];
            var own = defs.GetProperty(key).GetProperty("properties");
            Assert.Equal(
                property.Name is "a" or "b" ? "generic" : "plain",
                own.EnumerateObject().First().Name);
        }
    }
}
