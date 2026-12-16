using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsSignalOrderTests
{
    private const McpSignalKind Tools = McpSignalKind.ToolsChanged;

    private const McpSignalKind Events = McpSignalKind.EventsChanged;

    private static CancellationTokenSource Detector() => new(TimeSpan.FromSeconds(10));

    private sealed class Gate : IDisposable
    {
        private readonly TaskCompletionSource entered = new();
        private readonly TaskCompletionSource release = new();
        private readonly List<McpSignalKind> seen = [];
        private int calls;

        internal Gate(InMemoryMcpChangeSignal signal, int expected)
        {
            Done = new TaskCompletionSource();
            subscription = signal.Subscribe(kind =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.TrySetResult();
                    release.Task.Wait();
                }

                lock (seen) seen.Add(kind);
                if (seen.Count == expected) Done.TrySetResult();
            });
        }

        private readonly IDisposable subscription;

        internal TaskCompletionSource Done { get; }

        internal Task Entered => entered.Task;

        internal IReadOnlyList<McpSignalKind> Seen
        {
            get
            {
                lock (seen) return [.. seen];
            }
        }

        internal void Release() => release.TrySetResult();

        public void Dispose()
        {
            release.TrySetResult();
            subscription.Dispose();
        }
    }

    [Fact(DisplayName = "[UC-044][UC-045] [APIL-108] one serial subscriber sees ToolsChanged and EventsChanged in the "
                        + "order published: the first call is held, the alternating rest queues behind it")]
    public async Task Kinds_are_delivered_in_the_order_published()
    {
        var signal = new InMemoryMcpChangeSignal();
        using var gate = new Gate(signal, 5);
        using var detector = Detector();

        signal.Publish(Tools);
        await gate.Entered.WaitAsync(detector.Token);
        foreach (var kind in new[] { Events, Tools, Events, Tools }) signal.Publish(kind);
        gate.Release();
        await gate.Done.Task.WaitAsync(detector.Token);

        Assert.Equal([Tools, Events, Tools, Events, Tools], gate.Seen);
        Assert.Equal(0, signal.DroppedCount);
    }

    [Fact(DisplayName = "[UC-044][UC-045] [APIL-108] at the pending limit a mixed-kind sequence drops the overflow and "
                        + "counts it: a dropped EventsChanged is never delivered as ToolsChanged")]
    public async Task Overflow_of_mixed_kinds_is_dropped_not_converted()
    {
        var signal = new InMemoryMcpChangeSignal(2);
        using var gate = new Gate(signal, 3);
        using var detector = Detector();

        signal.Publish(Tools);
        await gate.Entered.WaitAsync(detector.Token);
        foreach (var kind in new[] { Events, Tools, Events, Events }) signal.Publish(kind);
        gate.Release();
        await gate.Done.Task.WaitAsync(detector.Token);

        Assert.Equal([Tools, Events, Tools], gate.Seen);
        Assert.Equal(2, signal.DroppedCount);
    }

    [Fact(DisplayName = "[UC-044][UC-045] [APIL-108] the tool registry and the event registry publish on the one "
                        + "default signal and a subscriber sees the two kinds in the order the mutations ran")]
    public async Task The_two_registries_share_the_signal_in_order()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var signal = Assert.IsType<InMemoryMcpChangeSignal>(provider.GetRequiredService<IMcpChangeSignal>());
        using var gate = new Gate(signal, 4);
        using var detector = Detector();
        var tool = new McpRuntimeTool(
            new McpToolSpec("alarm", "a tool", []), null, new McpToolSecurity(McpToolAccess.Public),
            _ => Task.FromResult("{}"));

        provider.GetRequiredService<IMcpToolRegistry>().Add(tool);
        await gate.Entered.WaitAsync(detector.Token);
        provider.GetRequiredService<IMcpEventTypeRegistry>().Add(Type("alarm"));
        provider.GetRequiredService<IMcpToolRegistry>().Remove("alarm");
        provider.GetRequiredService<IMcpEventTypeRegistry>().Remove("alarm");
        gate.Release();
        await gate.Done.Task.WaitAsync(detector.Token);

        Assert.Equal([Tools, Events, Tools, Events], gate.Seen);
    }
}
