// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
// APIL-25 TL7-1: the measured window is repeated and the least figure is judged, and the warm-up runs the measured
// expression itself (see Measure).
using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Dimension", "Speed")]
public sealed class PerfRouteTokenReaderTests
{
    private const long AllocationBudget = 4096;

    // GC.GetAllocatedBytesForCurrentThread is not exact: now and then a warm window that holds the nominal 160 bytes
    // reads 2.7 to 7.5 KB, usually with no collection in it (seen at 7,560 bytes in a full unit run, at 4,232 as the
    // first test of a fresh process, and at 4,520 and 5,640 beside a thread that allocates). A real per-character
    // allocation is megabytes in EVERY window, so the test judges the least figure of up to Attempts windows, stopping
    // at the first one inside the budget: the counter's noise cannot fail it, a defect cannot pass it, and the budget
    // stays what it was.
    private const int Attempts = 10;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Long_template_does_not_allocate_per_character(bool useEscapedBraces)
    {
        var prefix = new string(useEscapedBraces ? '{' : 'a', 2_000_000);

        var template = prefix + "/{tenantId}";

        WarmUp("things/{tenantId}");

        var (allocated, names) = Measure(template);

        Assert.Equal("tenantId", Assert.Single(names));

        Assert.True(allocated <= AllocationBudget, $"Allocated {allocated:N0} bytes.");
    }

    [Fact]
    public void Many_nested_unclosed_braces_do_not_require_a_stack()
    {
        var template = string.Concat(Enumerable.Repeat("{a", 100_000));

        WarmUp("{a");

        var (allocated, names) = Measure(template);

        Assert.Empty(names);

        Assert.True(allocated <= AllocationBudget, $"Allocated {allocated:N0} bytes.");
    }

    // The exact expression that Measure times, on a short template of the same shape, so the first call of ToArray over
    // the reader's list and the tiering of Names are over before the first window.
    private static void WarmUp(string shortTemplate)
    {
        for (var i = 0; i < 32; i++)
        {
            _ = RouteTokenReader.Names(shortTemplate).ToArray();
        }
    }

    private static (long Allocated, string[] Names) Measure(string template)
    {
        var least = long.MaxValue;

        var names = Array.Empty<string>();

        for (var attempt = 0; attempt < Attempts && least > AllocationBudget; attempt++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            names = RouteTokenReader.Names(template).ToArray();

            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return (least, names);
    }
}
