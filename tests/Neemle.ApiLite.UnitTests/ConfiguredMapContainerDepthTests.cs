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

    private const int Width = 2100;

    private static string Fillers() => string.Concat(Enumerable.Range(0, Width).Select(i =>
        "public sealed class F" + i + " { public int N { get; set; } } "));

    private static string Fan(int fillers) => "public sealed class Fan" + fillers + " { "
        + string.Concat(Enumerable.Range(0, fillers).Select(i => "public F" + i + "? P" + i + " { get; set; } "))
        + "public Holder? H { get; set; } } ";

    private static string Diamond() => string.Concat(Enumerable.Range(0, 13).Select(i => "public sealed class D" + i
        + (i < 12 ? " { public D" + (i + 1) + "? X { get; set; } public D" + (i + 1) + "? Y { get; set; } } "
            : " { public int N { get; set; } } ")))
        + "public sealed class Shared { public D0? Diamond { get; set; } public Holder? Late { get; set; } } ";

    private static Compilation Compile(string types) => GeneratorCompileHarness.Compile(
        "MapDepth" + Guid.NewGuid().ToString("N"),
        "using System.Collections.Generic; using Neemle.ApiLite; namespace M { " + types + " }",
        GeneratorCompileHarness.ShippedReferences());

    private static readonly Lazy<Compilation> Chains =
        new(() => Compile(string.Concat(new[] { 1, 31, 32, 33, 40, 62, 63, 64, 65 }.Select(Chain))));

    private static readonly Lazy<Compilation> Wide = new(() => Compile(
        "public sealed class Holder { " + Marker + " } " + Fillers() + Diamond()
        + string.Concat(new[] { 10, 1998, 1999, 2050 }.Select(Fan))));

    [Theory(DisplayName = "[UC-030] [APIL-131] the walk for a marker below the top level sees every level the "
                          + "OpenAPI body walk describes: 63 levels below the body are refused, the 64th is "
                          + "APILITE066's")]
    [InlineData(1, true)]
    [InlineData(31, true)]
    [InlineData(32, true)]
    [InlineData(33, true)]
    [InlineData(40, true)]
    [InlineData(62, true)]
    [InlineData(63, true)]
    [InlineData(64, false)]
    [InlineData(65, false)]
    public void The_walk_goes_as_deep_as_the_openapi_walk(int depth, bool refused)
    {
        var body = Chains.Value.GetTypeByMetadataName("M.C" + depth + "_0")!;

        Assert.Equal(!refused, ConfiguredMapContainer.Reachable(body, out var refusal));
        Assert.Equal(refused, refusal.Contains("carries [McpConfiguredMap] below the top level"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131] the walk looks at the 2000th distinct type and no later one")]
    [InlineData(10, true)]
    [InlineData(1998, true)]
    [InlineData(1999, false)]
    [InlineData(2050, false)]
    public void The_walk_stops_after_2000_types(int fillers, bool refused)
    {
        var body = Wide.Value.GetTypeByMetadataName("M.Fan" + fillers)!;

        Assert.Equal(!refused, ConfiguredMapContainer.Reachable(body, out _));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131] a type that many members share is walked once, so it does not spend the "
                        + "budget that a marked member after it needs")]
    public void A_shared_type_is_walked_once()
    {
        var body = Wide.Value.GetTypeByMetadataName("M.Shared")!;

        Assert.False(ConfiguredMapContainer.Reachable(body, out var refusal));
        Assert.Contains("'Shared.late.bag' carries [McpConfiguredMap] below the top level", refusal);
    }
}
