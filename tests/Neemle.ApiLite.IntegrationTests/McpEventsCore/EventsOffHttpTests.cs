using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class EventsOffHttpTests : IAsyncLifetime
{
    private EventsHttpRig rig = null!;

    public async Task InitializeAsync() => rig = await EventsHttpRig.StartAsync(events: false);

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Theory(DisplayName = "[SEC][UC-045] [APIL-108 AC2] with Events off every events/* method answers 404 and -32601 "
                          + "on the modern era, the same as an unknown method")]
    [InlineData("events/list")]
    [InlineData("events/poll")]
    [InlineData("events/stream")]
    [InlineData("events/subscribe")]
    [InlineData("events/unsubscribe")]
    public async Task Events_off_is_method_not_found(string method)
    {
        var reply = await rig.ModernAsync(method);
        var unknown = await rig.ModernAsync("tools/unknown");

        Assert.Equal(404, reply.Status);
        Assert.Equal(unknown.Status, reply.Status);
        GoldenJson.AssertByteExact(
            unknown.Body.Replace("tools/unknown", method, StringComparison.Ordinal), reply.Body);
        Assert.Contains("\"code\":-32601", reply.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-108 AC2] with Events off every events/* method answers -32601 on the "
                          + "legacy era and the extension is not advertised")]
    [InlineData("events/list")]
    [InlineData("events/poll")]
    [InlineData("events/subscribe")]
    [InlineData("events/unsubscribe")]
    public async Task Events_off_is_method_not_found_on_the_legacy_era(string method)
    {
        var reply = await rig.LegacyAsync(method);
        var discover = await rig.ModernAsync("server/discover");

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"code\":-32601", reply.Body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(discover.Body);
        var capabilities = document.RootElement.GetProperty("result").GetProperty("capabilities");
        Assert.False(capabilities.TryGetProperty("extensions", out _));
    }
}
