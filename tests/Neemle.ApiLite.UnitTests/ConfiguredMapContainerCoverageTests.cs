using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): ConfiguredMapContainer on the symbols of a compiled source: how the marker's two
// opt-ins are read, what the container's node says for each combination of them, and which nested types the walk for
// a marker below the top level descends into and which it leaves alone.
[Trait("Layer", "Unit")]
public sealed class ConfiguredMapContainerCoverageTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using Neemle.ApiLite;
        namespace M
        {
            public enum Kind { A }
            public interface IThing { }
            public sealed class Leaf { public int N { get; set; } }
            public sealed class Walker
            {
                public Walker? Next { get; set; }
                public Leaf? Leaf { get; set; }
                public Leaf[]? Many { get; set; }
                public Dictionary<string, Leaf>? ByKey { get; set; }
                public Kind Which { get; set; }
                public IThing? Thing { get; set; }
                public string? Text { get; set; }
                public DateTime When { get; set; }
                public int[]? Numbers { get; set; }
            }
            public sealed class Marked
            {
                [McpConfiguredMap] public Dictionary<string, string>? Plain { get; set; }
                [McpConfiguredMap(AllowsStringArrayValues = true)]
                public Dictionary<string, string>? Arrays { get; set; }
                [McpConfiguredMap(AllowsObjectValues = true)] public Dictionary<string, string>? Objects { get; set; }
                [McpConfiguredMap(AllowsStringArrayValues = true, AllowsObjectValues = true)]
                public Dictionary<string, string>? Both { get; set; }
                [McpConfiguredMap(AllowsStringArrayValues = false)] public Dictionary<string, string>? Off { get; set; }
                [McpConfiguredMap(AllowsObjectValues = false)]
                public Dictionary<string, string>? OffObjects { get; set; }
                [McpConfiguredMap(AllowsStringArrayValues = "x", AllowsObjectValues = 5)]
                public Dictionary<string, string>? Broken { get; set; }
                [McpConfiguredMap] public Dictionary<string, string> Strict { get; set; } = new();
                public Dictionary<string, string>? Unmarked { get; set; }
            }
            public sealed class Open<T> { public T? Value { get; set; } public T[]? Many { get; set; } }
            public sealed class Buries { public Marked? Inner { get; set; } public Leaf[]? Leaves { get; set; } }
            public sealed class BuriesInMap { public Dictionary<string, Marked>? Inner { get; set; } }
        }
        """;

    private static readonly GeneratorCompileHarness.Uncompilable WrongOptIns = new(
        "member Broken writes the two opt-ins with values of the wrong type",
        "CS0029 Cannot implicitly convert type 'string' to 'bool'",
        "CS0029 Cannot implicitly convert type 'int' to 'bool'");

    private static readonly Lazy<Compilation> Compiled = new(() =>
        GeneratorCompileHarness.Compile(
            "MapCoverage", Source, GeneratorCompileHarness.ShippedReferences(), doesNotCompile: WrongOptIns));

    private static INamedTypeSymbol Type(string name) => Compiled.Value.GetTypeByMetadataName("M." + name)!;

    private static IPropertySymbol Property(string type, string name) =>
        Type(type).GetMembers(name).OfType<IPropertySymbol>().Single();

    [Theory(DisplayName = "the marker's two opt-ins are read from what is written, and a member without the marker "
                          + "has no verdict")]
    [InlineData("Plain", false, false)]
    [InlineData("Arrays", true, false)]
    [InlineData("Objects", false, true)]
    [InlineData("Both", true, true)]
    [InlineData("Off", false, false)]
    [InlineData("OffObjects", false, false)]
    [InlineData("Broken", false, false)]
    public void The_opt_ins_are_read(string name, bool arrays, bool objects)
    {
        var verdict = ConfiguredMapContainer.Marks(Property("Marked", name))!;

        Assert.Equal((arrays, objects), (verdict.ArrayValuesAllowed, verdict.ObjectValuesAllowed));
        Assert.Null(ConfiguredMapContainer.Marks(Property("Marked", "Unmarked")));
    }

    [Theory(DisplayName = "each combination of the opt-ins publishes its own value list and its own sentence")]
    [InlineData("Plain", ConfiguredMapContainer.ScalarValues)]
    [InlineData("Objects", ConfiguredMapContainer.ScalarOrObjectValues)]
    public void Each_combination_has_its_node(string name, string values)
    {
        var parts = ConfiguredMapContainer.Split(ConfiguredMapContainer.Marks(Property("Marked", name))!, false);

        Assert.Contains(values, parts.Head);
    }

    [Fact(DisplayName = "the four combinations publish four different nodes")]
    public void The_four_combinations_are_four_nodes()
    {
        var nodes = new[] { "Plain", "Arrays", "Objects", "Both" }
            .Select(n => ConfiguredMapContainer.Split(ConfiguredMapContainer.Marks(Property("Marked", n))!, false))
            .Select(p => p.Head + "|" + p.Sentence)
            .ToArray();

        Assert.Equal(4, nodes.Distinct().Count());
    }

    [Fact(DisplayName = "a container is typed as nullable only when the surface asks and its type is annotated")]
    public void The_type_of_a_container_follows_its_nullability()
    {
        var nullable = ConfiguredMapContainer.Marks(Property("Marked", "Plain"))!;
        var strict = ConfiguredMapContainer.Marks(Property("Marked", "Strict"))!;

        Assert.StartsWith("\"type\":[\"object\",\"null\"]", ConfiguredMapContainer.Split(nullable, true).Head);
        Assert.StartsWith("\"type\":\"object\"", ConfiguredMapContainer.Split(nullable, false).Head);
        Assert.StartsWith("\"type\":\"object\"", ConfiguredMapContainer.Split(strict, true).Head);
        Assert.StartsWith("\"type\":\"object\"", ConfiguredMapContainer.Split(strict, false).Head);
    }

    [Fact(DisplayName = "an open generic body, whose members have type parameters for types, is reachable")]
    public void An_open_generic_is_reachable() =>
        Assert.True(ConfiguredMapContainer.Reachable(Type("Open`1"), out _));

    [Theory(DisplayName = "a body whose walk reaches itself again, a class, an array or a map of classes, an enum, an "
                          + "interface, a string, a struct that is a scalar and an array of numbers is reachable")]
    [InlineData("Walker")]
    [InlineData("Leaf")]
    public void A_body_without_a_marker_below_is_reachable(string name)
    {
        Assert.True(ConfiguredMapContainer.Reachable(Type(name), out var refusal));
        Assert.Equal("", refusal);
    }

    [Theory(DisplayName = "a marker below the top level is refused, through a property, an array and a map")]
    [InlineData("Buries", "Buries.inner.plain")]
    [InlineData("BuriesInMap", "BuriesInMap.inner.plain")]
    public void A_marker_below_the_top_level_is_refused(string name, string where)
    {
        Assert.False(ConfiguredMapContainer.Reachable(Type(name), out var refusal));
        Assert.Contains($"'{where}' carries [McpConfiguredMap] below the top level", refusal);
    }
}
