// Section 803 provenance: APIL-204, FULL, round 2.
using System;
using Neemle.ApiLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ValidationPerformanceTests
{
    private const string Email = "user@example.com";
    private const int Iterations = 10_000;

    private static bool LegacyEmail(string value)
    {
        return string.IsNullOrEmpty(value)
            || value.Contains('@');
    }

    private static long MeasureAllocations(
        Func<string, bool> validator)
    {
        for (var i = 0; i < Iterations; i++)
        {
            validator(Email);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        var valid = true;

        for (var i = 0; i < Iterations; i++)
        {
            valid &= validator(Email);
        }

        var allocated =
            GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(valid);

        return allocated;
    }

    [Fact]
    public void Email_DoesNotRegressAllocationCost()
    {
        var baseline = MeasureAllocations(LegacyEmail);

        var current = MeasureAllocations(
            ValidationFormats.IsEmail
        );

        Assert.True(
            current <= baseline,
            $"Legacy: {baseline} bytes; " +
            $"Current: {current} bytes."
        );
    }
}
