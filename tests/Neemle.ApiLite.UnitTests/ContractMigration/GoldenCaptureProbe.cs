using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class GoldenCaptureProbe
{
    [Fact]
    public void Capture() => Assert.Fail(DemoBuild.Hash(DemoBuild.Demo.Generated["ApiLite.McpTools.g.cs"]));
}
