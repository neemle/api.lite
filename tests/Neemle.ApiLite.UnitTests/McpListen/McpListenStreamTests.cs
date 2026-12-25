using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpListenStreamTests
{
    private const string Honoured = """{"toolsListChanged":true}""";

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96 AC2] the acknowledgement names only the honoured subset of the "
                          + "filter, and a filter with no supported key still opens")]
    [InlineData("""{"notifications":{"toolsListChanged":true}}""", Honoured)]
    [InlineData(
        """{"notifications":{"promptsListChanged":true,"toolsListChanged":true,"resourcesListChanged":true,"""
        + """ "resourceSubscriptions":["file:///a"]}}""",
        Honoured)]
    [InlineData("""{"notifications":{"resourcesListChanged":true,"resourceSubscriptions":["file:///a"]}}""", "{}")]
    [InlineData("""{"notifications":{"toolsListChanged":false}}""", "{}")]
    [InlineData("""{"notifications":{}}""", "{}")]
    [InlineData("{}", "{}")]
    [InlineData(null, "{}")]
    [InlineData("null", "{}")]
    public async Task The_acknowledgement_names_the_honoured_subset(string? parameters, string honoured)
    {
        var rig = new McpListenRig();
        var added = rig.Registry.NextAdded;

        var call = await rig.StartAsync(parameters, "\"sub-1\"");

        Assert.Equal(McpListenRig.Acknowledged("\"sub-1\"", honoured), await call.Sink.NextAsync());
        var subscription = await added.WaitAsync(McpListenRig.Detector);
        Assert.Equal(honoured == Honoured, subscription.ToolsListChanged);
        Assert.Equal("\"sub-1\"", subscription.Id);
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-167 AC3] params or a filter that is not an object, or an opt-in that "
                          + "is not a boolean, is -32602 with HTTP 400 and takes no slot")]
    [InlineData("\"none\"", "params")]
    [InlineData("1", "params")]
    [InlineData("[]", "params")]
    [InlineData("""{"notifications":{"toolsListChanged":"true"}}""", "toolsListChanged is not a boolean")]
    [InlineData("""{"notifications":{"toolsListChanged":1}}""", "toolsListChanged is not a boolean")]
    [InlineData("""{"notifications":{"toolsListChanged":{}}}""", "toolsListChanged is not a boolean")]
    [InlineData("""{"notifications":[true]}""", "notifications is not an object")]
    [InlineData("""{"notifications":"x"}""", "notifications is not an object")]
    public async Task A_filter_that_cannot_be_read_is_refused(string parameters, string flaw)
    {
        var rig = new McpListenRig();

        var call = await rig.StartAsync(parameters);
        await call.EndedAsync();

        Assert.Equal(400, call.Context.Response.StatusCode);
        GoldenJson.AssertByteExact(PollWire.Failure(-32602, "Invalid params: " + flaw), await call.Sink.NextAsync());
        Assert.Equal(0, rig.Budget.Taken);
        Assert.Empty(rig.Registry.Open);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC3] keep-alive comments follow the configured interval on the "
                        + "configured time provider")]
    public async Task Keep_alive_follows_the_time_provider()
    {
        var rig = new McpListenRig();
        var call = await rig.OpenAsync();

        rig.Time.Advance(McpListenRig.Interval - TimeSpan.FromTicks(1));
        Assert.Equal(0, call.Sink.Unread);
        rig.Time.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(": keep-alive\n\n", await call.Sink.NextAsync());
        rig.Time.Advance(McpListenRig.Interval);
        Assert.Equal(": keep-alive\n\n", await call.Sink.NextAsync());

        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC3] queued notifications are written in order after the "
                        + "acknowledgement")]
    public async Task Notifications_are_written_in_order()
    {
        var rig = new McpListenRig();
        var call = await rig.OpenAsync();

        Assert.True(call.Subscription.Send(McpListenRig.Json(1)));
        Assert.True(call.Subscription.Send(McpListenRig.Json(2)));

        Assert.Equal(McpListenRig.Frame("{\"n\":1}"), await call.Sink.NextAsync());
        Assert.Equal(McpListenRig.Frame("{\"n\":2}"), await call.Sink.NextAsync());
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC3] the host shutdown token ends each stream with the complete "
                        + "result frame and frees its slot")]
    public async Task Shutdown_ends_each_stream_with_the_complete_result()
    {
        var rig = new McpListenRig();
        var first = await rig.OpenAsync(id: "1");
        var second = await rig.OpenAsync(id: "\"two\"");

        await rig.Stopping.CancelAsync();

        Assert.Equal(McpListenRig.Completed("1"), await first.Sink.NextAsync());
        Assert.Equal(McpListenRig.Completed("\"two\""), await second.Sink.NextAsync());
        await first.EndedAsync();
        await second.EndedAsync();
        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
        Assert.False(first.Lifetime.Aborted);
        Assert.Equal(0, rig.Registry.DroppedCount);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC3] a stream opened while the host stops is acknowledged and then "
                        + "completed")]
    public async Task A_stream_opened_while_stopping_is_completed()
    {
        var rig = new McpListenRig();
        await rig.Stopping.CancelAsync();

        var call = await rig.StartAsync(id: "4");

        Assert.Equal(McpListenRig.Acknowledged("4", Honoured), await call.Sink.NextAsync());
        Assert.Equal(McpListenRig.Completed("4"), await call.Sink.NextAsync());
        await call.EndedAsync();
        Assert.Empty(rig.Registry.Open);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC5] a client that disconnects is removed, gets no complete frame and "
                        + "accepts no further notification")]
    public async Task A_disconnected_client_is_removed()
    {
        var rig = new McpListenRig();
        var call = await rig.OpenAsync();

        await call.CloseAsync();

        await rig.Registry.Removal(call.Subscription).WaitAsync(McpListenRig.Detector);
        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
        Assert.Equal(0, call.Sink.Unread);
        Assert.False(call.Subscription.Send(McpListenRig.Json(1)));
        Assert.Equal(0, rig.Registry.DroppedCount);
        Assert.False(call.Lifetime.Aborted);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC5] a failed notification write removes the registration")]
    public async Task A_failed_write_removes_the_registration()
    {
        var rig = new McpListenRig();
        var call = await rig.OpenAsync();
        call.Sink.Gate = _ => Task.FromException(new IOException("gone"));

        call.Subscription.Send(McpListenRig.Json(1));

        await call.EndedAsync();
        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
        Assert.Equal(0, call.Sink.Unread);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC5] a stream whose acknowledgement cannot be written is never "
                        + "registered and keeps no slot")]
    public async Task A_failed_acknowledgement_registers_nothing()
    {
        var rig = new McpListenRig();
        var added = rig.Registry.NextAdded;

        var call = await rig.StartAsync(gate: _ => Task.FromException(new IOException("gone")));

        await call.EndedAsync();
        Assert.False(added.IsCompleted);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC8] a stalled writer is closed once its queue is full and does not "
                        + "hold back another stream")]
    public async Task A_stalled_writer_is_closed_and_isolated()
    {
        var rig = new McpListenRig(options => options.StreamQueueFrames = 2);
        var stalled = await rig.OpenAsync(id: "1");
        var healthy = await rig.OpenAsync(id: "2");
        await StallAsync(stalled);

        foreach (var number in new[] { 1, 2 })
        {
            Assert.True(stalled.Subscription.Send(McpListenRig.Json(number)));
            Assert.True(healthy.Subscription.Send(McpListenRig.Json(number)));
            Assert.Equal(McpListenRig.Frame("{\"n\":" + number + "}"), await healthy.Sink.NextAsync());
        }

        Assert.False(stalled.Run.IsCompleted);
        Assert.False(stalled.Subscription.Send(McpListenRig.Json(3)));
        Assert.False(stalled.Subscription.Send(McpListenRig.Json(4)));
        await rig.Registry.Removal(stalled.Subscription).WaitAsync(McpListenRig.Detector);
        await stalled.EndedAsync();

        Assert.True(stalled.Lifetime.Aborted);
        Assert.Equal(1, rig.Registry.DroppedCount);
        Assert.Equal([healthy.Subscription], rig.Registry.Open);
        Assert.Equal(1, rig.Budget.Taken);
        Assert.Equal(0, stalled.Sink.Unread);
        Assert.True(healthy.Subscription.Send(McpListenRig.Json(5)));
        Assert.Equal(McpListenRig.Frame("{\"n\":5}"), await healthy.Sink.NextAsync());
        await healthy.CloseAsync();
    }

    private static async Task StallAsync(McpListenCall call)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Sink.Gate = async token =>
        {
            entered.TrySetResult();
            await never.Task.WaitAsync(token);
        };
        Assert.True(call.Subscription.Send(McpListenRig.Json(0)));
        await entered.Task.WaitAsync(McpListenRig.Detector);
    }
}
