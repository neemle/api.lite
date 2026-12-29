using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221 AC3: the body graph takes a tool's shapes from the plan of each parameter.
[Trait("Layer", "Unit")]
public sealed class PlannedShapeTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Shapes
        {
            public sealed record Signer(string Name);
            public sealed record Line(string Label);
            public sealed record Patch(string Title);
            public sealed record Half(Uri Address, string Title);

            public sealed class Tools
            {
                [McpTool("shapes.set")]
                public Task<Outcome<int>> Set(
                    Uri address, Patch patch, IReadOnlyList<Line>? lines, Half half, [CurrentUser] Signer signer,
                    CancellationToken abort) =>
                    throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "[APIL-221] AC3 a refused parameter or member hides no shape, and a parameter the framework "
        + "supplies is none")]
    public void A_refused_parameter_hides_no_shape()
    {
        var compilation = GeneratorCompileHarness.Compile("PlannedShapes", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var graph = BodyGraph.Of(compilation, ApiLiteBindings.Default, []);

        Assert.Equal(
            ["Shapes.Half", "Shapes.Line", "Shapes.Patch"],
            graph.McpShapes.Select(x => x.ToDisplayString()).ToArray());
    }
}
