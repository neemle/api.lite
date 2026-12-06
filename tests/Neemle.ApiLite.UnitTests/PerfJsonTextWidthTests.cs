// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
using System;
using System.Text;
using System.Text.Json;
using Neemle.ApiLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Dimension", "Speed")]
public sealed class PerfJsonTextWidthTests
{
    private const int Width = 262_144;
    private const long AllocationBudget = 256 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shallow_wide_document_has_bounded_auxiliary_allocations(bool malformedFirstElement)
    {
        var json = new StringBuilder(Width * 2 + 64);

        json.Append("{\"payload\":[");

        if (malformedFirstElement)
        {
            json.Append("\"\\ud800\",");
        }

        for (var i = 0; i < Width; i++)
        {
            if (i != 0)
                json.Append(',');

            json.Append('0');
        }

        json.Append("]}");

        using var document = JsonDocument.Parse(json.ToString());

        using var warmup = JsonDocument.Parse("{\"payload\":[0,1]}");

        for (var i = 0; i < 32; i++)
        {
            _ = JsonText.IsWellFormed(warmup.RootElement);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        var result = JsonText.IsWellFormed(document.RootElement);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(!malformedFirstElement, result);

        Assert.True(
            allocated <= AllocationBudget,
            $"Width: {Width:N0}; allocated: {allocated:N0} bytes; budget: {AllocationBudget:N0} bytes.");
    }
}
