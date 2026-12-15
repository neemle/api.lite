using Microsoft.Extensions.Logging;
using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class RefusedSubscriptionTests
{
    private const string Declared = "\"capabilities\":{\"tools\":{\"listChanged\":true}}";

    private const string NotDeclared = "\"capabilities\":{\"tools\":{}}";

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a signal that refuses the subscription: discover declares no "
                        + "listChanged, listen acknowledges nothing and stays open, and a mutation delivers nothing")]
    public async Task A_refused_subscription_offers_nothing()
    {
        using var rig = new RefusedSubscriptionRig();

        Assert.Contains(NotDeclared, await rig.DiscoverAsync(), StringComparison.Ordinal);
        var (call, first) = await rig.OpenAsync("1");
        rig.Tools.Add(Tool("runtime.a"));

        Assert.Equal(McpListenRig.Acknowledged("1", "{}"), first);
        await ListChangedRig.NothingElseAsync(call);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the subscription is asked for again: once the signal accepts, "
                        + "discover declares, a new stream is acknowledged and told, the earlier one stays silent")]
    public async Task An_accepted_retry_offers_what_it_delivers()
    {
        using var rig = new RefusedSubscriptionRig();
        var (early, _) = await rig.OpenAsync("1");

        rig.Signal.Refusing = false;
        var declared = await rig.DiscoverAsync();
        var (late, first) = await rig.OpenAsync("2");
        rig.Tools.Add(Tool("runtime.a"));

        Assert.Contains(Declared, declared, StringComparison.Ordinal);
        Assert.Equal(McpListenRig.Acknowledged("2", ListChangedRig.Honoured), first);
        Assert.Equal(ListChangedRig.Notification("2"), await late.Sink.NextAsync());
        await ListChangedRig.NothingElseAsync(early);
        await early.CloseAsync();
        await late.CloseAsync();
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] each refused attempt is logged as a warning that carries the adapter's "
                        + "exception")]
    public async Task A_refusal_is_logged()
    {
        using var rig = new RefusedSubscriptionRig();

        await rig.DiscoverAsync();

        Assert.Equal(rig.Signal.Asked, rig.Log.Entries.Count);
        Assert.NotEmpty(rig.Log.Entries);
        Assert.All(rig.Log.Entries, entry =>
        {
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.Equal("bus not connected", Assert.IsType<InvalidOperationException>(entry.Error).Message);
        });
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a listen registry with no log reports the refusal without failing")]
    public void A_refusal_without_a_log_is_reported()
    {
        var signal = new RefusingSignal();
        using var registry = new McpListenRegistry(signal: signal);

        Assert.False(registry.Subscribe());
        Assert.Equal(2, signal.Asked);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] an accepting signal is subscribed once however many requests ask")]
    public async Task An_accepted_subscription_is_not_repeated()
    {
        using var rig = new RefusedSubscriptionRig();
        rig.Signal.Refusing = false;

        await rig.DiscoverAsync();
        var (one, _) = await rig.OpenAsync("1");
        await rig.DiscoverAsync();
        var (two, _) = await rig.OpenAsync("2");

        Assert.Equal(1, rig.Signal.Asked);
        Assert.Empty(rig.Log.Entries);
        await one.CloseAsync();
        await two.CloseAsync();
    }
}
