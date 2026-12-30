// Reviewer-authored test: APIL-221, FULL pass, round 1. Its source is unchanged.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PlannedShapeWorkTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Work
        {
            public sealed record Draft(
                string Title, string Description, Guid Owner, int Count,
                bool Enabled, double Weight, string? Note, Guid? Parent);

            public sealed class Tools
            {
                [McpTool("draft.put")]
                public Task<Outcome<int>> Put(Draft draft) =>
                    throw new NotImplementedException();
            }
        }
        """;

    [Fact]
    public void A_body_parameter_contributes_one_graph_candidate()
    {
        var compilation = GeneratorCompileHarness.Compile("Work", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var action = compilation.GetTypeByMetadataName("Work.Tools")!
            .GetMembers("Put").OfType<IMethodSymbol>().Single();
        var generator = new McpToolGenerator();

        var shape = Assert.Single(generator.PlannedShapes(action, compilation));

        Assert.Equal("Work.Draft", shape.ToDisplayString());
    }
}
