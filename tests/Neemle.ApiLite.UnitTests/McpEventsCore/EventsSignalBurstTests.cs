using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsSignalBurstTests
{
    private const McpSignalKind Tools = McpSignalKind.ToolsChanged;

    private const McpSignalKind Events = McpSignalKind.EventsChanged;

    private static CancellationTokenSource Detector() => new(TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[UC-044][UC-045] [APIL-108] a full queue of one kind does not drop the only signal of the "
                        + "other kind: a kind not yet waiting is kept, a kind already waiting is dropped, and a "
                        + "value that is no kind is dropped")]
    public async Task A_burst_of_one_kind_keeps_the_other_kind()
    {
        var signal = new InMemoryMcpChangeSignal(2);
        using var gate = new EventsSignalGate(signal, 4);
        using var detector = Detector();

        signal.Publish(Events);
        await gate.Entered.WaitAsync(detector.Token);
        foreach (var kind in new[] { Events, Events, Tools, Events, Tools, (McpSignalKind)3 }) signal.Publish(kind);
        gate.Release();
        await gate.Done.Task.WaitAsync(detector.Token);

        Assert.Equal([Events, Events, Events, Tools], gate.Seen);
        Assert.Equal(3, signal.DroppedCount);
    }

    [Fact(DisplayName = "[UC-044][UC-045] [APIL-108] the queue stays bounded: past the limit it holds one more entry "
                        + "of each defined kind and nothing else, however long the burst")]
    public async Task The_queue_stays_bounded()
    {
        var signal = new InMemoryMcpChangeSignal(1);
        using var gate = new EventsSignalGate(signal, 3);
        using var detector = Detector();

        signal.Publish(Tools);
        await gate.Entered.WaitAsync(detector.Token);
        for (var i = 0; i < 100; i++) signal.Publish(i % 2 == 0 ? Events : Tools);
        gate.Release();
        await gate.Done.Task.WaitAsync(detector.Token);

        Assert.Equal([Tools, Events, Tools], gate.Seen);
        Assert.Equal(98, signal.DroppedCount);
    }
}
