using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DiscoveryTruthTableTests
{
    private static Action<IServiceCollection> Ports(bool registry, bool signal) => services =>
    {
        if (!registry) services.RemoveAll<IMcpToolRegistry>();
        if (!signal) services.RemoveAll<IMcpChangeSignal>();
    };

    private static async Task<(string Capabilities, long DiscoverTtl, long ListTtl, string Scopes)> ReadAsync(
        DiscoveryRig rig)
    {
        using var discover = JsonDocument.Parse((await rig.ModernAsync(DiscoveryRig.Discover)).Body);
        using var list = JsonDocument.Parse((await rig.ModernAsync(DiscoveryRig.List)).Body);
        var first = discover.RootElement.GetProperty("result");
        var second = list.RootElement.GetProperty("result");
        return (
            first.GetProperty("capabilities").GetRawText(),
            first.GetProperty("ttlMs").GetInt64(),
            second.GetProperty("ttlMs").GetInt64(),
            first.GetProperty("cacheScope").GetString() + "," + second.GetProperty("cacheScope").GetString());
    }

    [Theory(DisplayName = "[UC-040][UC-042] [APIL-93 AC4 AC5] over {registry, tools, signal}: the tools capability is "
                          + "there iff a registry or a tool is, and ttlMs is 0 only for a registry with no signal")]
    [InlineData(true, true, true, """{"tools":{"listChanged":true}}""", 60000)]
    [InlineData(true, true, false, """{"tools":{}}""", 0)]
    [InlineData(true, false, true, """{"tools":{"listChanged":true}}""", 60000)]
    [InlineData(true, false, false, """{"tools":{}}""", 0)]
    [InlineData(false, true, true, """{"tools":{}}""", 60000)]
    [InlineData(false, true, false, """{"tools":{}}""", 60000)]
    [InlineData(false, false, true, "{}", 60000)]
    [InlineData(false, false, false, "{}", 60000)]
    public async Task Capabilities_and_ttl_follow_the_ports(
        bool registry, bool tools, bool signal, string capabilities, long ttl)
    {
        await using var rig = await DiscoveryRig.StartAsync(
            DiscoveryFixtureHost.Registration(tools ? DiscoveryFixtureHost.Three : []),
            services: Ports(registry, signal));

        var read = await ReadAsync(rig);

        Assert.Equal((capabilities, ttl, ttl, "public,public"), read);
    }

    [Theory(DisplayName = "[UC-042] [APIL-93 AC4] ttlMs is the host's CacheTtl unless a registry has no signal; "
                          + "cacheScope stays public here (filtering is APIL-104, the access descriptor APIL-174)")]
    [InlineData(5000, true, true, 5000)]
    [InlineData(5000, false, true, 5000)]
    [InlineData(5000, false, false, 5000)]
    [InlineData(5000, true, false, 0)]
    [InlineData(0, true, true, 0)]
    [InlineData(1, true, true, 1)]
    public async Task The_host_option_sets_ttl(int milliseconds, bool registry, bool signal, long ttl)
    {
        await using var rig = await DiscoveryRig.StartAsync(
            DiscoveryFixtureHost.Registration(DiscoveryFixtureHost.Three),
            options: options => options.Mcp.CacheTtl = TimeSpan.FromMilliseconds(milliseconds),
            services: Ports(registry, signal));

        var read = await ReadAsync(rig);

        Assert.Equal((ttl, ttl, "public,public"), (read.DiscoverTtl, read.ListTtl, read.Scopes));
    }

    [Fact(DisplayName = "[UC-042] [APIL-93 AC4] CacheTtl is 60 seconds by default, takes zero and refuses a negative")]
    public void Cache_ttl_is_bounded()
    {
        var options = new McpOptions();

        Assert.Equal(TimeSpan.FromSeconds(60), options.CacheTtl);
        options.CacheTtl = TimeSpan.Zero;
        Assert.Equal(TimeSpan.Zero, options.CacheTtl);
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => options.CacheTtl = TimeSpan.FromTicks(-1));
        Assert.Contains("CacheTtl is not negative", refused.Message, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.Zero, options.CacheTtl);
    }
}
