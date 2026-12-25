using System.Collections;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushRecoveryTests
{
    private static readonly string Failed =
        Notification("error", "\"error\":{\"code\":-32603,\"message\":\"Internal error\"}");

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a registry that throws at a read gives one error frame, keeps "
                        + "the stream open and delivery resumes")]
    public async Task The_registry_fails_at_a_read()
    {
        var types = new FailingTypeRegistry();
        using var rig = Registered(types);
        var call = await rig.ActiveAsync();

        types.Failing = true;
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        await rig.TickAsync();
        await rig.Clock.ArmedAsync();
        var silent = call.Sink.Unread;
        types.Failing = false;
        rig.Clock.Advance(1000);

        Assert.Equal("evt_1", await call.EventIdAsync());
        Assert.Equal(0, silent);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a registry that throws at the check before an event holds the "
                        + "event back and delivers it once the check can be made")]
    public async Task The_registry_fails_at_a_check()
    {
        var types = new FailingTypeRegistry();
        var reads = 0;
        var source = new PollSource(_ =>
        {
            types.Failing = ++reads == 2;
            return reads == 1 ? Batch("c1") : Batch("c2", Occurrence("evt_1", "c2"));
        });
        using var rig = Registered(types, services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.ActiveAsync();

        await rig.TickAsync();
        Assert.Equal(Failed, await call.NextAsync());
        types.Failing = false;
        await rig.TickAsync();

        Assert.Equal("evt_1", await call.EventIdAsync());
        Assert.Equal([null, "c1", "c1"], source.Reads.Select(x => x.Cursor));
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] a registry that throws at a heartbeat does not spin; the next "
                        + "heartbeat comes an interval later")]
    public async Task The_registry_fails_at_a_heartbeat()
    {
        var types = new FailingTypeRegistry();
        using var rig = Registered(types, configure: options => options.EventStreamReadMs = 100000);
        var head = await rig.HeadAsync();
        var call = await rig.ActiveAsync();

        types.Failing = true;
        await rig.TickAsync(30000);
        Assert.Equal(Failed, await call.NextAsync());
        Assert.Equal(30000, await rig.Clock.ArmedAsync());
        rig.Clock.Advance(30000);
        Assert.Equal(30000, await rig.Clock.ArmedAsync());
        var silent = call.Sink.Unread;
        types.Failing = false;
        rig.Clock.Advance(30000);

        Assert.Equal(Notification("heartbeat", "\"cursor\":\"" + head + "\""), await call.NextAsync());
        Assert.Equal(0, silent);
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC11] maxAgeMs stays in force while the replayed batch is not "
                        + "delivered, and ends once it is")]
    public async Task The_age_limit_outlasts_a_failed_delivery()
    {
        var types = new FailingTypeRegistry();
        var reads = 0;
        var source = new PollSource(_ =>
        {
            types.Failing = ++reads == 1;
            return Batch("c1", Occurrence("evt_1", "c1"));
        });
        using var rig = Registered(types, services => services.AddSingleton<IMcpEventSource>(source));
        var writes = 0;
        var call = await rig.ActiveAsync(new PushAsk(Params("c0", "\"maxAgeMs\":5000"))
        {
            Gate = _ =>
            {
                if (++writes == 2) types.Failing = false;
                return Task.CompletedTask;
            },
        });

        Assert.Equal(Failed, await call.NextAsync());
        Assert.Equal("evt_1", await call.EventIdAsync());
        await rig.TickAsync();
        Assert.Equal("evt_1", await call.EventIdAsync());

        var age = TimeSpan.FromMilliseconds(5000);
        Assert.Equal(new TimeSpan?[] { age, age, null }, source.Reads.Select(x => x.MaxAge));
        await call.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC4] an occurrence is rendered only when it is its turn to be "
                        + "written")]
    public async Task One_occurrence_at_a_time()
    {
        var log = new List<string>();
        var events = new Watched(log, [Occurrence("evt_1", "one"), Occurrence("evt_2", "two")]);
        var source = new PollSource(_ => new McpEventBatch(events, "c", false, false));
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));
        var call = await rig.ActiveAsync(new PushAsk(Params())
        {
            Gate = _ =>
            {
                log.Add("write");
                return Task.CompletedTask;
            },
        });

        await call.EventIdAsync();
        await call.EventIdAsync();

        Assert.Equal(["write", "take evt_1", "write", "take evt_2", "write"], log);
        await call.CloseAsync();
    }

    private static PushRig Registered(
        FailingTypeRegistry types, Action<IServiceCollection>? services = null,
        Action<McpOptions>? configure = null) => new(configure, collection =>
        {
            collection.AddSingleton<IMcpEventTypeRegistry>(types);
            services?.Invoke(collection);
        });

    private sealed class Watched(List<string> log, McpEventOccurrence[] items) : IReadOnlyList<McpEventOccurrence>
    {
        public int Count => items.Length;

        public McpEventOccurrence this[int index] => items[index];

        public IEnumerator<McpEventOccurrence> GetEnumerator()
        {
            foreach (var item in items)
            {
                log.Add("take " + item.EventId);
                yield return item;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
