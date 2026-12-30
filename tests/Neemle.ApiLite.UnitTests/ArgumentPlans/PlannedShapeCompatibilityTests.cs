// Reviewer-authored test: APIL-221, FULL pass, round 1. Its source is unchanged.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PlannedShapeCompatibilityTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace System.Threading
        {
            public sealed record CancellationToken(string Value);
        }

        namespace Compatibility
        {
            public sealed class Tools
            {
                [McpTool("token.read")]
                public Task<Outcome<int>> Read(System.Threading.CancellationToken token) =>
                    throw new NotImplementedException();
            }
        }
        """;

    [Fact]
    public void A_source_declared_positional_token_remains_a_graph_shape()
    {
        var compilation = GeneratorCompileHarness.Compile("Compatibility", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var graph = BodyGraph.Of(compilation, ApiLiteBindings.Default, []);

        Assert.Contains(graph.McpShapes, shape =>
            shape.ToDisplayString() == "System.Threading.CancellationToken");
    }
}
