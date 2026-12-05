using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63 (TL round 2, B1): a closed generic spelt in code where nullable annotations are off and the same generic
// spelt where they are on are one record, so they share one definition under one key.
[Trait("Layer", "Unit")]
public sealed class McpSchemaObliviousGenericKeyTests
{
    private static JsonElement Document(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaObliviousGeneric",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe.Root")!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    [Fact(DisplayName = "Box<Addr> spelt with nullable annotations off and on is one record under one key")]
    public void Oblivious_and_not_annotated_are_one_record()
    {
        var root = Document("[McpEnvelope] public sealed record Root(\n#nullable disable\n"
            + "    Box<Addr> A, Box<Addr> B,\n#nullable enable\n    Box<Addr> C, Box<Addr> D);\n"
            + "public sealed record Box<T>(Tip X, Tip Y, T V);\n"
            + "public sealed record Addr(string S);\n"
            + "public sealed record Tip(string Text);\n");

        var keys = root.GetProperty("$defs").EnumerateObject().Select(d => d.Name).ToArray();
        Assert.Equal(new[] { "Probe.Box_Probe.Addr_" }, keys);
    }
}
