// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-13).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2CountBeforeBoundaryTests
{
    [Theory]
    [InlineData(1023, 1)]
    [InlineData(1024, 1)]
    [InlineData(1025, 0)]
    public void Reach_boundary_matches_documented_contract(
        int gap,
        int expected)
    {
        var source =
            "x" + new string(' ', gap) + ")";

        Assert.Equal(
            expected,
            GeneratedText.CountBefore(
                source, "x", ")"));
    }

    [Theory]
    [InlineData(1023, 1)]
    [InlineData(1024, 1)]
    [InlineData(1025, 0)]
    public void Comment_boundary_matches_documented_contract(
        int gap,
        int expected)
    {
        var source =
            "x/*" + new string('c', gap - 4) + "*/)";

        Assert.Equal(
            expected,
            GeneratedText.CountBefore(
                source, "x", ")"));
    }
}
