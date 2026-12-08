// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-02).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System;
using System.Threading.Tasks;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2CountBeforeTerminationTests
{
    [Fact]
    public async Task Empty_needle_is_rejected()
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(
            async () =>
            {
                await Task.Run(
                    () => GeneratedText.CountBefore(
                        "", "", ")"))
                    .WaitAsync(TimeSpan.FromSeconds(2));
            });
    }
}
