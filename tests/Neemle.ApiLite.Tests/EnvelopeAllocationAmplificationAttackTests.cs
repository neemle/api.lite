using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EnvelopeAllocationAmplificationAttackTests
{
    [Fact]
    public void Shared_child_types_do_not_multiply_schema_allocations()
    {
        var small = Prepare(6);
        var large = Prepare(10);
        _ = small();
        _ = large();

        var smallBytes = Allocated(small);
        var largeBytes = Allocated(large);
        Assert.True(largeBytes <= 4 * smallBytes,
            $"7 types allocated {smallBytes}; 11 types allocated {largeBytes}");
    }

    private static long Allocated(Func<string> render)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var schema = render();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(schema);
        return bytes;
    }

    private static Func<string> Prepare(int depth)
    {
        var source = "using Neemle.ApiLite; namespace AllocationProbe;\n"
            + "[McpEnvelope, McpSchemaProse(\"Root\")]\n";
        for (var i = 0; i < depth; i++)
            source += $"public sealed record N{i}(N{i + 1} A, N{i + 1} B);\n";
        source += $"public sealed record N{depth}(string Value);\n";
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeAllocation", source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(depth + 1, BodyGraph.Of(
            compilation, ApiLiteBindings.Default, []).Types.Length);
        var root = compilation.GetTypeByMetadataName("AllocationProbe.N0")!;
        var models = new Dictionary<SyntaxTree, SemanticModel>();

        string Render()
        {
            var schema = McpEnvelopeSchema.Build(
                compilation, models, MapProse.Default, root, out var error);
            Assert.Equal("", error);
            return Assert.IsType<string>(schema);
        }

        _ = Render();
        return Render;
    }
}
