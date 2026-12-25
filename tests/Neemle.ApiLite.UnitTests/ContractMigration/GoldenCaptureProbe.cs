using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class GoldenCaptureProbe
{
    [Fact]
    public void Capture() => Assert.Fail(string.Join(
        " ",
        new[] { "ApiLite.McpTools.g.cs", "ApiLite.Endpoints.g.cs", "ApiLite.OpenApi.g.cs" }
            .Select(hint => hint + "=" + DemoBuild.Hash(DemoBuild.Demo.Generated[hint]))));
}
