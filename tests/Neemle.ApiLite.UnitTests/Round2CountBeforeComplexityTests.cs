// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-15).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2CountBeforeComplexityTests(
    ITestOutputHelper output)
{
    [Fact]
    public void Long_followers_do_not_reintroduce_quadratic_work()
    {
        LinearityProof.IsLinear(
            output,
            4_000,
            n => new string('x', n) + ")",
            (text, n) =>
            {
                var follower = new string('x', n - 1);

                Assert.Equal(
                    1,
                    GeneratedText.CountBefore(
                        text, "x", follower));
            });
    }
}
