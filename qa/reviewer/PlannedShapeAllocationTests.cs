// Reviewer-authored test: APIL-221, FULL pass, round 2. Its source is unchanged.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PlannedShapeAllocationTests
{
    private const string Source = """
        #nullable enable
        using Neemle.ApiLite;

        namespace Allocation
        {
            public sealed record Draft(/*members*/);

            public sealed class Tools
            {
                [McpTool("draft.put")]
                public void Put(Draft draft) { }
            }
        }
        """;

    [Fact]
    public void Discovering_a_body_shape_does_not_repeat_the_quadratic_constructor_walk()
    {
        var members = string.Join(", ", Enumerable.Range(0, 128).Select(i => $"string Field{i}"));
        var source = Source.Replace("/*members*/", members, StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile("Allocation", source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var action = compilation.GetTypeByMetadataName("Allocation.Tools")!
            .GetMembers("Put").OfType<IMethodSymbol>().Single();
        var generator = new McpToolGenerator();
        var type = action.Parameters[0].Type;

        INamedTypeSymbol Baseline() => generator.BodyShapeOf(type)!;
        INamedTypeSymbol Planned() => generator.PlannedShapes(action, compilation).Single();

        Assert.True(SymbolEqualityComparer.Default.Equals(Baseline(), Planned()));
        var baseline = Allocated(Baseline);
        var planned = Allocated(Planned);

        Assert.InRange(planned, 0L, baseline + baseline / 2);
    }

    private static long Allocated(Func<INamedTypeSymbol> discover)
    {
        for (var i = 0; i < 3; i++) GC.KeepAlive(discover());

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 8; i++) GC.KeepAlive(discover());
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
