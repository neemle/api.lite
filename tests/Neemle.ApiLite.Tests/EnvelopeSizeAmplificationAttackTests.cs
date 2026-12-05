using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EnvelopeSizeAmplificationAttackTests
{
    [Fact]
    public void Shared_child_types_do_not_multiply_published_schema_size()
    {
        var small = Schema(6);
        var large = Schema(10);
        Assert.True(large.Length <= 4L * small.Length,
            $"7 types produced {small.Length} chars; "
            + $"11 types produced {large.Length} chars");
    }

    private static string Schema(int depth)
    {
        var source = "using Neemle.ApiLite; namespace SizeProbe;\n"
            + "[McpEnvelope, McpSchemaProse(\"Root\")]\n";
        for (var i = 0; i < depth; i++)
            source += $"public sealed record N{i}(N{i + 1} A, N{i + 1} B);\n";
        source += $"public sealed record N{depth}(string Value);\n";
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeSize", source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(depth + 1, BodyGraph.Of(
            compilation, ApiLiteBindings.Default, []).Types.Length);
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(),
            MapProse.Default,
            compilation.GetTypeByMetadataName("SizeProbe.N0")!,
            out var error);
        Assert.Equal("", error);
        return Assert.IsType<string>(schema);
    }
}
