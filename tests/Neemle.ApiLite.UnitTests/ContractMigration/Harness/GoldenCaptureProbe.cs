using Xunit;

namespace Neemle.ApiLite.Tests;

// Temporary: prints the demo's golden hashes into the CI log, to be removed once they are re-captured.
[Trait("Layer", "Unit")]
public sealed class GoldenCaptureProbe
{
    [Fact]
    public void Print_the_demo_hashes() =>
        Assert.Fail("capture " + string.Join(" ", DemoBuild.Demo.Generated
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => file.Key + "=" + DemoBuild.Hash(file.Value))));
}
