using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ListChangedFanOutTests
{
    private static async Task<McpListenCall> OpenDeclinedAsync(ListChangedRig rig)
    {
        var added = rig.Registry.NextAdded;
        var call = await rig.StartAsync();
        Assert.Equal(McpListenRig.Acknowledged("1", "{}"), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        return call;
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-98 AC1] a registry add, schema replacement and removal each write "
                          + "exactly one list_changed with the subscriptionId on an opted-in stream")]
    [InlineData("add")]
    [InlineData("replace")]
    [InlineData("remove")]
    public async Task A_registry_mutation_notifies_once(string mutation)
    {
        using var rig = new ListChangedRig();
        if (mutation != "add") rig.Tools.Add(ListChangedRig.Tool("apil98_seed"));
        var call = await rig.OpenAsync();

        if (mutation == "add") rig.Tools.Add(ListChangedRig.Tool("apil98_new"));
        if (mutation == "replace")
            rig.Tools.Replace(ListChangedRig.Tool("apil98_seed", new McpToolArgumentSpec("n", "integer", true, null)));
        if (mutation == "remove") rig.Tools.Remove("apil98_seed");

        Assert.Equal(ListChangedRig.Notification("1"), await call.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-98 AC2] a stream that did not opt in receives nothing while an "
                          + "opted-in stream is notified")]
    [InlineData("{}")]
    [InlineData("""{"notifications":{"toolsListChanged":false}}""")]
    [InlineData("""{"notifications":{"promptsListChanged":true}}""")]
    public async Task Only_opted_in_streams_are_notified(string parameters)
    {
        using var rig = new ListChangedRig();
        var silent = await rig.OpenAsync(parameters, "1");
        var opted = await rig.OpenAsync(id: "2");

        rig.Changed();

        Assert.Equal(ListChangedRig.Notification("2"), await opted.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(silent);
        await silent.CloseAsync();
        await opted.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC3] the notification is the golden literal and carries no tool name "
                        + "although the registry call names one")]
    public async Task The_notification_names_no_tool()
    {
        using var rig = new ListChangedRig();
        var call = await rig.OpenAsync(id: "\"sub-7\"");

        rig.Tools.Add(ListChangedRig.Tool("apil98_secret_tool"));
        var frame = await call.Sink.NextAsync();

        Assert.Equal(
            "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{"
            + "\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":\"sub-7\"}}}\n\n",
            frame);
        Assert.DoesNotContain("apil98_secret_tool", frame, StringComparison.Ordinal);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC4] a host Publish(ToolsChanged) with no registry mutation notifies "
                        + "every opted-in stream")]
    public async Task A_host_signal_notifies()
    {
        using var rig = new ListChangedRig();
        var first = await rig.OpenAsync(id: "1");
        var second = await rig.OpenAsync(id: "\"two\"");

        rig.Changed();

        Assert.Equal(ListChangedRig.Notification("1"), await first.Sink.NextAsync());
        Assert.Equal(ListChangedRig.Notification("\"two\""), await second.Sink.NextAsync());
        Assert.Equal(0, rig.Tools.Version);
        await first.CloseAsync();
        await second.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC4] a signal of another kind writes nothing")]
    public async Task Another_kind_writes_nothing()
    {
        using var rig = new ListChangedRig();
        var call = await rig.OpenAsync();

        rig.Signal.Publish((McpSignalKind)2);

        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[UC-044] [APIL-98] one signal subscription serves every stream and ends with the host's "
                        + "services")]
    public async Task One_subscription_serves_every_stream()
    {
        var rig = new ListChangedRig();
        var first = await rig.OpenAsync(id: "1");
        var second = await rig.OpenAsync(id: "2");

        Assert.Equal(1, rig.Signal.Subscribers);
        await first.CloseAsync();
        await second.CloseAsync();
        rig.Dispose();

        Assert.Equal(0, rig.Signal.Subscribers);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98] a stream is not told of a change already delivered to the "
                        + "registry before it was opened")]
    public async Task An_earlier_change_is_not_told()
    {
        using var rig = new ListChangedRig();
        var first = await rig.OpenAsync(id: "1");
        rig.Changed();
        Assert.Equal(ListChangedRig.Notification("1"), await first.Sink.NextAsync());

        var second = await rig.OpenAsync(id: "2");

        await ListChangedRig.NothingElseAsync(second);
        await first.CloseAsync();
        await second.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC5] a host that removed the change signal still opens streams, "
                        + "whose acknowledgement honours nothing and which are told of nothing")]
    public async Task Without_a_signal_a_stream_is_silent()
    {
        using var rig = new ListChangedRig(signalled: false);
        var call = await OpenDeclinedAsync(rig);

        rig.Tools.Add(ListChangedRig.Tool("apil98_unsignalled"));

        Assert.Equal(0, rig.Signal.Subscribers);
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-98 AC5] a host that removed the tool registry honours nothing in the "
                        + "acknowledgement and writes nothing on a published signal")]
    public async Task Without_a_registry_a_stream_is_silent()
    {
        using var rig = new ListChangedRig(registered: false);
        var call = await OpenDeclinedAsync(rig);

        rig.Changed();

        Assert.Equal(1, rig.Signal.Subscribers);
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }
}
