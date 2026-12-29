using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-220 QA), head only: the plan of an action whose marks carry every list-valued field.
public sealed class QaPlanProbeTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace QaPlan
        {
            public enum Colour { Red, Green }
            public static class Limits { public const int Max = 7; }
            public sealed record Line(string Label);
            public sealed record Draft(
                [property: Required, MaxLength(10), ApiParam("one of {values}, at most {Max}", ValuesFrom = typeof(Colour),
                    NumbersFrom = typeof(Limits))] string Title,
                [property: ApiParam("v", Values = new[] { "a", "b" })] string? Kind,
                IReadOnlyList<Line> Lines);

            public sealed class Actions
            {
                public void Rich([ApiParam("x", Values = new[] { "p", "q" })] string key,
                    [ApiParam("{values}", ValuesFrom = typeof(Colour))] string colour, Draft draft) { }
            }
        }
        """;

    private static ArgumentPlan Read()
    {
        var compilation = GeneratorCompileHarness.Compile("QaPlan", Source, McpGoldenReferences.All(), uniqueName: false);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var method = compilation.GetTypeByMetadataName("QaPlan.Actions")!
            .GetMembers("Rich").OfType<IMethodSymbol>().Single();
        return new McpToolGenerator().PlanOf(method, compilation);
    }

    [Fact]
    public void Two_reads_of_marked_arguments_are_equal()
    {
        var first = Read();
        var second = Read();

        foreach (var x in first.Entries)
            Console.WriteLine($"QAPLAN {x.Slot} role={x.Role} required={x.Required} nullable={x.Nullable} "
                + $"demand={x.Demand} validated={x.Validated} rules={x.Rules.Length} doc={x.Doc?.Description} "
                + $"values={x.Doc?.PublishedValues.Length}");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }
}
