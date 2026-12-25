using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class GoldenCaptureProbe
{
    [Fact]
    public void Print_the_demo_endpoints_hash() =>
        Assert.Fail("capture " + DemoBuild.Hash(DemoBuild.Demo.Generated["ApiLite.Endpoints.g.cs"]));
}
