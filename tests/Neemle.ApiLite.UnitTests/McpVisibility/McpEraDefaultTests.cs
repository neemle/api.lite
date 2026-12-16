using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpEraDefaultTests
{
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}"""
        + ""","serverInfo":{"name":"pin-server","version":"1.2.3"}}}""";

    [Fact(DisplayName = "[UC-041][APIL-104 AC7] the era default is Both, on McpOptions and on ApiLiteOptions.Mcp")]
    public void The_default_era_is_both()
    {
        Assert.Equal(McpEras.Both, new McpOptions().Eras);
        Assert.Equal(McpEras.Both, new ApiLiteOptions().Mcp.Eras);
    }

    [Fact(DisplayName = "[UC-041][APIL-104 AC7] a host that sets no era serves the modern list and discover to a "
                        + "marked request and the legacy list and initialize, byte for byte, to an unmarked one")]
    public async Task A_host_with_no_era_serves_both()
    {
        await using var rig = await VisibilityRig.StartAsync(StandardRegistration());

        var discover = await rig.ModernAsync("server/discover", null);
        var modern = await rig.ModernAsync("tools/list", null);
        var legacy = await rig.LegacyAsync("tools/list", null);
        var initialize = await rig.LegacyAsync("initialize", null);

        Assert.Equal(200, discover.Status);
        Assert.Contains(
            "\"supportedVersions\":[\"2026-07-28\",\"2025-06-18\"]", discover.Body, StringComparison.Ordinal);
        Assert.Contains("\"resultType\":\"complete\"", modern.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("resultType", legacy.Body, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(Initialize, initialize.Body);
    }

    [Fact(DisplayName = "[UC-041][APIL-104 AC7] a host configured Legacy-only is unchanged: a marked request is "
                        + "refused, the unmarked list and initialize are served")]
    public async Task A_legacy_only_host_is_unchanged()
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(), options => options.Mcp.Eras = McpEras.Legacy);

        var refused = await rig.ModernAsync("tools/list", null);
        var legacy = await rig.LegacyAsync("tools/list", null);
        var initialize = await rig.LegacyAsync("initialize", null);

        Assert.Equal(400, refused.Status);
        Assert.Contains("-32022", refused.Body, StringComparison.Ordinal);
        Assert.Equal([Open], VisibilityCallers.NamesOf(legacy.Body));
        GoldenJson.AssertByteExact(Initialize, initialize.Body);
    }
}
