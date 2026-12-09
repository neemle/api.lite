using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// AC1, AC2 and AC7 of APIL-81: what the default registry publishes, and when. The signal is a recording double that
// reads the registry's Version at the moment it is called, so "after the swap" is a value, not a timing.
[Trait("Layer", "Unit")]
public class McpChangeSignalRegistryTests
{
    private static (InMemoryMcpToolRegistry Registry, RecordingSignal Signal) Rig()
    {
        InMemoryMcpToolRegistry? registry = null;
        var signal = new RecordingSignal(() => registry!.Version);
        registry = new InMemoryMcpToolRegistry(() => Base, null, signal);
        return (registry, signal);
    }

    [Fact(DisplayName = "[APIL-81][SEC][UC-044] AC1 a batch of three mutations publishes exactly one ToolsChanged, "
                        + "and it is published after the swap: the subscriber sees the new Version")]
    public void A_batch_of_three_publishes_one_signal_after_the_swap()
    {
        var (registry, signal) = Rig();

        var version = registry.Apply(
            [McpToolChange.Add(Tool("runtime.a")), McpToolChange.Add(Tool("runtime.b")),
             McpToolChange.Replace(Replacement("base.alpha", "replaced"))]);

        Assert.Equal(1, version);
        Assert.Equal([(McpSignalKind.ToolsChanged, 1L)], signal.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC2 each single add, replace and remove publishes one signal, in order, each at "
                        + "the Version it produced")]
    public void Each_single_mutation_publishes_one_signal()
    {
        var (registry, signal) = Rig();

        registry.Add(Tool("runtime.a"));
        registry.Replace(Replacement("base.alpha", "replaced"));
        registry.Remove("runtime.a");

        Assert.Equal(
            [(McpSignalKind.ToolsChanged, 1L), (McpSignalKind.ToolsChanged, 2L), (McpSignalKind.ToolsChanged, 3L)],
            signal.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC2 a refused add and a refused batch publish nothing and leave Version unchanged")]
    public void A_refused_mutation_publishes_nothing()
    {
        var (registry, signal) = Rig();
        registry.Add(Tool("runtime.a"));

        Refusal(() => registry.Add(Tool("base.zeta")));
        Refusal(() => registry.Apply([McpToolChange.Add(Tool("runtime.b")), McpToolChange.Add(Tool("runtime.a"))]));
        Refusal(() => registry.Remove("runtime.unknown"));

        Assert.Equal(1, registry.Version);
        Assert.Equal([(McpSignalKind.ToolsChanged, 1L)], signal.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC2 an empty batch changes nothing and so publishes nothing: Version is returned "
                        + "as it was")]
    public void An_empty_batch_does_not_signal()
    {
        var (registry, signal) = Rig();
        registry.Add(Tool("runtime.a"));

        var version = registry.Apply([]);

        Assert.Equal(1, version);
        Assert.Single(signal.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC2 a writer that loses the publication race publishes only for the attempt that "
                        + "wins: one signal per applied batch, none for the lost attempt")]
    public void A_lost_race_publishes_once_per_applied_batch()
    {
        var (registry, signal) = Rig();
        var overtaken = false;
        registry.BeforePublish = () =>
        {
            if (overtaken) return;
            overtaken = true;
            registry.Replace(Replacement("base.alpha", "from B"));
        };

        registry.Replace(Replacement("base.zeta", "from A"));

        Assert.Equal(2, registry.Version);
        Assert.Equal([(McpSignalKind.ToolsChanged, 1L), (McpSignalKind.ToolsChanged, 2L)], signal.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC7 the registry still constructs without a signal, and a mutation then publishes "
                        + "nothing and throws nothing")]
    public void The_signal_less_registry_still_works()
    {
        var plain = Registry();
        var withAuthorizer = new InMemoryMcpToolRegistry(() => Base, () => true);

        Assert.Equal(1, plain.Add(Tool("runtime.a")));
        Assert.Equal(1, withAuthorizer.Add(Tool("runtime.a")));
        Assert.Throws<ArgumentNullException>(() => new InMemoryMcpToolRegistry(() => Base, null, null!));
    }

    [Fact(DisplayName = "[APIL-81][SEC][UC-044] AC1 through the in-memory adapter a real subscriber is told after "
                        + "a batch of three and what it reads from the registry is the new Version")]
    public async Task A_real_subscriber_observes_the_new_version()
    {
        var signal = new InMemoryMcpChangeSignal();
        var registry = new InMemoryMcpToolRegistry(() => Base, null, signal);
        var seen = new TaskCompletionSource<long>();
        using var subscription = signal.Subscribe(_ => seen.TrySetResult(registry.Version));
        using var detector = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        registry.Apply([McpToolChange.Add(Tool("runtime.a")), McpToolChange.Add(Tool("runtime.b")),
                        McpToolChange.Add(Tool("runtime.c"))]);

        Assert.Equal(1, await seen.Task.WaitAsync(detector.Token));
    }
}
