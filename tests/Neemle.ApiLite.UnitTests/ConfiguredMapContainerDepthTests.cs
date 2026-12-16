using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapContainerDepthTests
{
    private const string Marker = "[McpConfiguredMap] public Dictionary<string, string>? Bag { get; set; }";

    private static string Chain(int marked) => string.Join(" ", Enumerable.Range(0, marked + 1).Select(i =>
        "public sealed class C" + marked + "_" + i + " { "
        + (i < marked ? "public C" + marked + "_" + (i + 1) + "? Next { get; set; }" : Marker) + " }"));

    private static string Fan(int width, int marked)
    {
        var members = Enumerable.Range(0, width).Select(i => "public F" + i + "? P" + i + " { get; set; } ");
        var types = Enumerable.Range(0, width).Select(i => "public sealed class F" + i
            + (i == marked ? " { " + Marker + " } " : " { public int N { get; set; } } "));
        return "public sealed class Root { " + string.Concat(members) + "} " + string.Concat(types);
    }

    private static Compilation Compile(string types) => GeneratorCompileHarness.Compile(
        "MapDepth" + Guid.NewGuid().ToString("N"),
        "using System.Collections.Generic; using Neemle.ApiLite; namespace M { " + types + " }",
        GeneratorCompileHarness.ShippedReferences());

    private static readonly Lazy<Compilation> Chains =
        new(() => Compile(string.Concat(new[] { 1, 31, 32, 33 }.Select(Chain))));

    [Theory(DisplayName = "[UC-030] [APIL-131] the walk for a marker below the top level sees the 32nd level of "
                          + "nested types and no deeper one")]
    [InlineData(1, true)]
    [InlineData(31, true)]
    [InlineData(32, false)]
    [InlineData(33, false)]
    public void The_walk_goes_32_levels_down(int depth, bool refused)
    {
        var body = Chains.Value.GetTypeByMetadataName("M.C" + depth + "_0")!;

        Assert.Equal(!refused, ConfiguredMapContainer.Reachable(body, out var refusal));
        Assert.Equal(refused, refusal.Contains("carries [McpConfiguredMap] below the top level"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131] the walk stops after 2000 distinct types: a marker among the first "
                        + "ones is refused, one among the later ones is not seen")]
    public void The_walk_stops_at_2000_types()
    {
        var early = Compile(Fan(2100, 10)).GetTypeByMetadataName("M.Root")!;
        var late = Compile(Fan(2100, 2050)).GetTypeByMetadataName("M.Root")!;

        Assert.False(ConfiguredMapContainer.Reachable(early, out _));
        Assert.True(ConfiguredMapContainer.Reachable(late, out _));
    }
}
