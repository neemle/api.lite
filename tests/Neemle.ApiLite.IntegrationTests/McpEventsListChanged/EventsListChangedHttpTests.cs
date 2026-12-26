using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class EventsListChangedHttpTests : IAsyncLifetime
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private EventsHttpRig rig = null!;

    public async Task InitializeAsync() => rig = await EventsHttpRig.StartAsync(events: true);

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    [Fact(DisplayName = "[SEC][UC-045] [APIL-167 AC1] over HTTP an opted-in stream is acknowledged and told that the "
                        + "event types changed")]
    public async Task The_notification_over_http()
    {
        using var detector = new CancellationTokenSource(Detector);
        using var request = EventsHttpRig.Request(
            "subscriptions/listen", """{"notifications":{"eventsListChanged":true}}""", EventsHttpRig.Version, null);
        request.Headers.Add("Accept", "text/event-stream");
        using var response = await rig.OpenAsync(request);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(detector.Token));
        var acknowledged = await FrameAsync(reader, detector.Token);

        rig.Registry.Add(EventsCoreFixtures.Type("orders"));
        var told = await FrameAsync(reader, detector.Token);

        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/subscriptions/acknowledged\","
            + "\"params\":{" + PollWire.Meta("1") + ",\"notifications\":{\"eventsListChanged\":true}}}\n\n",
            acknowledged);
        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/events/list_changed\","
            + "\"params\":{" + PollWire.Meta("1") + "}}\n\n",
            told);
    }

    [Fact(DisplayName = "[UC-040] [APIL-167 AC7] over HTTP server/discover declares the events listChanged")]
    public async Task Discover_declares_it()
    {
        var reply = await rig.ModernAsync("server/discover");

        Assert.Contains(
            "\"io.modelcontextprotocol/events\":{\"listChanged\":true}", reply.Body, StringComparison.Ordinal);
    }

    private static async Task<string> FrameAsync(StreamReader reader, CancellationToken token)
    {
        var frame = new StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            frame.Append(line).Append('\n');
            if (line.Length == 0) return frame.ToString();
        }

        return frame.ToString();
    }
}
