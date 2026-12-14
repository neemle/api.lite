using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ListChangedCapabilityTests
{
    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}"""
        + ""","serverInfo":{"name":"pin-server","version":"1.2.3"}}}""";

    private static Task<DiscoveryRig> StartAsync(bool registry, bool signal, McpEras eras) =>
        DiscoveryRig.StartAsync(LegacyPinHost.Registration, eras, services: services =>
        {
            if (!registry) services.RemoveAll<IMcpToolRegistry>();
            if (!signal) services.RemoveAll<IMcpChangeSignal>();
        });

    private static async Task<string> CapabilitiesAsync(IServiceProvider services)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        using var response = new MemoryStream();
        context.Response.Body = response;
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        var call = new McpModernCall(context, DiscoveryRig.Discover, "1", request.RootElement, new McpCaller(null));
        await (await McpServerDiscover.HandleAsync(call)).ExecuteAsync(context);
        using var answer = JsonDocument.Parse(Encoding.UTF8.GetString(response.ToArray()));
        return answer.RootElement.GetProperty("result").GetProperty("capabilities").GetRawText();
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-98 AC5] capabilities.tools.listChanged is true only with a registry, "
                          + "a change signal and the modern era enabled")]
    [InlineData(true, true, McpEras.Both, """{"tools":{"listChanged":true}}""")]
    [InlineData(true, true, McpEras.Modern, """{"tools":{"listChanged":true}}""")]
    [InlineData(false, true, McpEras.Both, """{"tools":{}}""")]
    [InlineData(true, false, McpEras.Both, """{"tools":{}}""")]
    [InlineData(true, true, McpEras.Legacy, """{"tools":{}}""")]
    public async Task List_changed_needs_registry_signal_and_modern(
        bool registry, bool signal, McpEras eras, string capabilities)
    {
        await using var rig = await StartAsync(registry, signal, eras);

        Assert.Equal(capabilities, await CapabilitiesAsync(rig.Services));
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-98 AC5] the legacy initialize keeps the pinned bytes whatever the "
                          + "registry, the signal and the eras are")]
    [InlineData(true, true, McpEras.Both)]
    [InlineData(true, true, McpEras.Legacy)]
    [InlineData(false, true, McpEras.Both)]
    [InlineData(true, false, McpEras.Both)]
    public async Task Initialize_is_unchanged(bool registry, bool signal, McpEras eras)
    {
        await using var rig = await StartAsync(registry, signal, eras);

        var reply = await rig.LegacyAsync("initialize");

        GoldenJson.AssertByteExact(Initialize, reply.Body);
    }
}
