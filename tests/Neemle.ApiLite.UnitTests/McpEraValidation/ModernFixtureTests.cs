using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// 803 provenance: APIL-86, pass FULL, round 1.
[Trait("Layer", "Unit")]
public sealed class ModernFixtureTests
{
    [Fact]
    public async Task Protocol_header_casing_does_not_change_fixture()
    {
        var rig = new EraRig();

        await using var host = await StartAsync(
            McpEras.Both, rig);

        using var client = ClientOf(host);

        await PostAsync(
            client,
            ToolsList,
            (VersionHeader.ToLowerInvariant(), Modern),
            (MethodHeader, "tools/list"));

        Assert.NotEmpty(rig.ServedLog);
    }
}
