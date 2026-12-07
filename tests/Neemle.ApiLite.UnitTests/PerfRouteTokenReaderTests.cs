// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Long_template_does_not_allocate_per_character(bool useEscapedBraces)
    {
        var prefix = new string(useEscapedBraces ? '{' : 'a', 2_000_000);

        var template = prefix + "/{tenantId}";

        for (var i = 0; i < 32; i++)
        {
            _ = RouteTokenReader.Names("things/{tenantId}");
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        var names = RouteTokenReader.Names(template).ToArray();

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("tenantId", Assert.Single(names));

        Assert.True(allocated <= AllocationBudget, $"Allocated {allocated:N0} bytes.");
    }

    [Fact]
    public void Many_nested_unclosed_braces_do_not_require_a_stack()
    {
        var template = string.Concat(Enumerable.Repeat("{a", 100_000));

        _ = RouteTokenReader.Names("{a");

        var before = GC.GetAllocatedBytesForCurrentThread();

        var names = RouteTokenReader.Names(template).ToArray();

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Empty(names);

        Assert.True(allocated <= AllocationBudget, $"Allocated {allocated:N0} bytes.");
    }
}
