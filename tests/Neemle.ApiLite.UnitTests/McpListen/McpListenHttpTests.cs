using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpListenHttpTests
{
    private const string Honoured = """{"toolsListChanged":true}""";

    private const string Refusal =
        """{"jsonrpc":"2.0","id":3,"error":{"code":-32000,"message":"Too many open streams"}}""";

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC1] over the real Kestrel host the acknowledgement is the first "
                        + "frame, with the request id and the honoured filter")]
    public async Task The_acknowledgement_is_the_first_frame()
    {
        await using var rig = await McpListenHttpRig.StartAsync();

        var stream = await rig.OpenAsync(McpListenHttpRig.Request("7"));
        Assert.True(stream.Subscription.Send(McpListenRig.Json(1)));

        Assert.Equal("text/event-stream", stream.Response.Content.Headers.ContentType!.ToString());
        Assert.Equal(McpListenRig.Acknowledged("7", Honoured), await stream.NextAsync());
        Assert.Equal(McpListenRig.Frame("{\"n\":1}"), await stream.NextAsync());
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96 AC4 AC10] with two slots the third listen is refused 503 with "
                          + "Retry-After, the first two stay open, and one principal can hold every slot")]
    [InlineData("alice", "bob", "carol")]
    [InlineData("alice", "alice", "bob")]
    public async Task The_excess_listen_is_refused(string first, string second, string third)
    {
        await using var rig = await McpListenHttpRig.StartAsync(
            options => options.MaxStreams = 2,
            services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>());
        var one = await rig.OpenAsync(McpListenHttpRig.Request("1", user: first));
        var two = await rig.OpenAsync(McpListenHttpRig.Request("2", user: second));

        using var refused = await rig.SendAsync(McpListenHttpRig.Request("3", user: third));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(["5"], refused.Headers.GetValues("Retry-After"));
        GoldenJson.AssertByteExact(Refusal, await refused.Content.ReadAsByteArrayAsync());
        Assert.Equal(2, rig.Registry.Open.Count);
        foreach (var (stream, id) in new[] { (one, "1"), (two, "2") })
        {
            Assert.Equal(McpListenRig.Acknowledged(id, Honoured), await stream.NextAsync());
            Assert.True(stream.Subscription.Send(McpListenRig.Json(9)));
            Assert.Equal(McpListenRig.Frame("{\"n\":9}"), await stream.NextAsync());
        }
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC5] a thousand open and abort cycles leave no registration and no "
                        + "slot behind")]
    public async Task Abort_cycles_leave_nothing()
    {
        await using var rig = await McpListenHttpRig.StartAsync();
        var client = new AbortableClient(rig.BaseAddress);

        for (var cycle = 0; cycle < 1000; cycle++)
        {
            var added = rig.Registry.NextAdded;
            using var request = client.Start(McpListenHttpRig.Request());
            using var response = await request.Response.WaitAsync(McpListenRig.Detector);
            var subscription = await added.WaitAsync(McpListenRig.Detector);

            await request.AbortAsync();

            await rig.Registry.Removal(subscription).WaitAsync(McpListenRig.Detector);
        }

        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC8] over a real socket a reader that stops reading is cut off once "
                        + "its queue is full, in the middle of the write that waits for it")]
    public async Task A_reader_that_stops_is_cut_off()
    {
        const int size = 32 * 1024 * 1024;
        await using var rig = await McpListenHttpRig.StartAsync(options => options.StreamQueueFrames = 2);
        var stream = await rig.OpenAsync(McpListenHttpRig.Request());
        await stream.NextAsync();
        var huge = new byte[size];
        huge.AsSpan().Fill((byte)'1');
        Assert.True(stream.Subscription.Send(huge));
        Assert.Equal("event: message", await stream.LineAsync());

        Assert.True(stream.Subscription.Send(McpListenRig.Json(1)));
        Assert.True(stream.Subscription.Send(McpListenRig.Json(2)));
        Assert.False(stream.Subscription.Send(McpListenRig.Json(3)));

        await rig.Registry.Removal(stream.Subscription).WaitAsync(McpListenRig.Detector);
        Assert.Equal(1, rig.Registry.DroppedCount);
        Assert.Equal(0, rig.Budget.Taken);
        Assert.InRange(await stream.DrainAsync(), 0, size - 1);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC3] over HTTP a quiet stream carries keep-alive comments and host "
                        + "shutdown ends it with the complete result")]
    public async Task Keep_alive_and_graceful_end_over_http()
    {
        await using var rig = await McpListenHttpRig.StartAsync(
            options => options.KeepAlive = McpListenRig.Interval);
        var stream = await rig.OpenAsync(McpListenHttpRig.Request("7"));
        Assert.Equal(McpListenRig.Acknowledged("7", Honoured), await stream.NextAsync());

        rig.Time.Advance(McpListenRig.Interval);
        Assert.Equal(": keep-alive\n\n", await stream.NextAsync());
        rig.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        Assert.Equal(McpListenRig.Completed("7"), await stream.NextAsync());
        Assert.Null(await stream.NextAsync());
        Assert.Empty(rig.Registry.Open);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC7] Last-Event-ID has no effect and nothing is replayed")]
    public async Task Last_event_id_replays_nothing()
    {
        await using var rig = await McpListenHttpRig.StartAsync();
        var earlier = await rig.OpenAsync(McpListenHttpRig.Request("1"));
        await earlier.NextAsync();
        earlier.Subscription.Send(McpListenRig.Json(1));
        Assert.Equal(McpListenRig.Frame("{\"n\":1}"), await earlier.NextAsync());
        var request = McpListenHttpRig.Request("2");
        request.Headers.Add("Last-Event-ID", "0");

        var resumed = await rig.OpenAsync(request);
        resumed.Subscription.Send(McpListenRig.Json(2));

        Assert.Equal(McpListenRig.Acknowledged("2", Honoured), await resumed.NextAsync());
        Assert.Equal(McpListenRig.Frame("{\"n\":2}"), await resumed.NextAsync());
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC6] on the legacy era there is no stream: listen is -32601 and GET "
                        + "is 405")]
    public async Task The_legacy_era_has_no_stream()
    {
        await using var rig = await McpListenHttpRig.StartAsync();
        var added = rig.Registry.NextAdded;

        using var listen = await rig.SendAsync(McpListenHttpRig.Request(modern: false));
        using var get = await rig.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/mcp"));

        Assert.Equal(HttpStatusCode.OK, listen.StatusCode);
        Assert.Equal("application/json", listen.Content.Headers.ContentType!.MediaType);
        Assert.Contains("\"code\":-32601", await listen.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, get.StatusCode);
        Assert.False(added.IsCompleted);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96 AC9] a listen that does not accept an event stream is 406 and an "
                          + "unauthenticated one is 401, before any stream")]
    [InlineData(null, "alice", 406)]
    [InlineData("application/json", "alice", 406)]
    [InlineData("text/event-stream", null, 401)]
    [InlineData("application/json", null, 401)]
    public async Task Refused_before_any_stream(string? accept, string? user, int status)
    {
        await using var rig = await McpListenHttpRig.StartAsync(
            services: services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>());
        var added = rig.Registry.NextAdded;

        using var response = await rig.SendAsync(McpListenHttpRig.Request(accept: accept, user: user));

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.False(added.IsCompleted);
        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC10] a listen sent as a notification is accepted and takes no slot")]
    public async Task A_notification_listen_takes_no_slot()
    {
        await using var rig = await McpListenHttpRig.StartAsync();
        var added = rig.Registry.NextAdded;

        using var response = await rig.SendAsync(McpListenHttpRig.Request(id: ""));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(added.IsCompleted);
        Assert.Equal(0, rig.Budget.Taken);
    }
}
