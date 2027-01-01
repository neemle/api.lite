using System;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-137 FULL 1")]
public sealed class SchemeAllocationTests
{
    [Fact]
    public void Scheme_membership_does_not_allocate()
    {
        const string schemes = "jwt,key";
        const string principalScheme = "key";
        const int iterations = 10_000;

        // Warm up the method before measuring.
        for (var i = 0; i < iterations; i++)
            SchemeList.Permits(schemes, principalScheme);

        var permitted = true;
        var allocated = long.MaxValue;

        // The smallest of up to five windows: one window may hold bytes that are not the method's, while an allocation
        // on every call shows in each of them.
        for (var window = 0; window < 5 && allocated != 0; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var i = 0; i < iterations; i++)
                permitted &= SchemeList.Permits(
                    schemes,
                    principalScheme);

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(permitted);
        Assert.Equal(0L, allocated);
    }
}
