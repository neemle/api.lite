using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventTypeBatchTests
{
    private readonly EventsSignalRecorder signal = new();

    private InMemoryMcpEventTypeRegistry Registry(McpEventDelivery enabled = McpEventDelivery.Poll) =>
        new(() => enabled, signal);

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a batch of two event types publishes exactly one EventsChanged and "
                        + "moves Version by one")]
    public void A_batch_publishes_one_signal()
    {
        var registry = Registry();

        var version = registry.Apply([McpEventTypeChange.Add(Type("a.one")), McpEventTypeChange.Add(Type("b.two"))]);

        Assert.Equal(1, version);
        Assert.Equal(1, registry.Version);
        Assert.Equal([McpSignalKind.EventsChanged], signal.Published);
        Assert.Equal(["a.one", "b.two"], Names(registry.Snapshot()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a refused batch publishes nothing, leaves Version and the snapshot as "
                        + "they were, and the first change is not kept")]
    public void A_refused_batch_publishes_nothing()
    {
        var registry = Registry();
        registry.Add(Type("kept"));
        var before = registry.Snapshot();

        var refusal = Refusal(() => registry.Apply(
            [McpEventTypeChange.Add(Type("fresh")), McpEventTypeChange.Add(WithoutAccess("naked"))]));

        Assert.Contains("'naked'", refusal.Message, StringComparison.Ordinal);
        Assert.Same(before, registry.Snapshot());
        Assert.Equal(1, registry.Version);
        Assert.Equal([McpSignalKind.EventsChanged], signal.Published);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] an empty batch changes nothing and publishes nothing")]
    public void An_empty_batch_is_nothing()
    {
        var registry = Registry();

        Assert.Equal(0, registry.Apply([]));
        Assert.Empty(signal.Published);
        Assert.Same(registry.Snapshot(), registry.Snapshot());
        Assert.True(registry.Snapshot().IsEmpty);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC8] there is no Replace: removing and adding in one batch is how a type "
                        + "changes, and it is one version and one signal")]
    public void Remove_then_add_in_one_batch()
    {
        var registry = Registry();
        registry.Add(Type("alarm", description: "old"));

        var version = registry.Apply(
            [McpEventTypeChange.Remove("alarm"), McpEventTypeChange.Add(Type("alarm", description: "new"))]);

        Assert.Equal(2, version);
        Assert.Equal("new", registry.Snapshot().Types["alarm"].Description);
        Assert.Equal(2, signal.Published.Count);
        Assert.DoesNotContain(
            typeof(IMcpEventTypeRegistry).GetMethods(),
            method => method.Name.Contains("Replace", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a type that is not registered cannot be removed, and the refusal "
                        + "publishes nothing")]
    public void Removing_an_unknown_type_is_refused()
    {
        var registry = Registry();

        Assert.Contains("'ghost'", Refusal(() => registry.Remove("ghost")).Message, StringComparison.Ordinal);
        Assert.Contains("'(no name)'", Refusal(() => registry.Remove(null!)).Message, StringComparison.Ordinal);
        Assert.Empty(signal.Published);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a removed type is gone and the removal is one signal")]
    public void A_type_is_removed()
    {
        var registry = Registry();
        registry.Add(Type("alarm"));

        Assert.Equal(2, registry.Remove("ALARM"));
        Assert.True(registry.Snapshot().IsEmpty);
        Assert.Equal(2, signal.Published.Count);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a change that is missing or has no kind is refused")]
    public void A_missing_change_is_refused()
    {
        var registry = Registry();

        Assert.Contains("missing or unknown", Refusal(() => registry.Apply([null!])).Message, StringComparison.Ordinal);
        Assert.Contains(
            "'x'", Refusal(() => registry.Apply([new McpEventTypeChange(0, "x", null)])).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "'(no name)'",
            Refusal(() => registry.Apply([new McpEventTypeChange(McpEventTypeChangeKind.Add, "x", null)])).Message,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] the registry works on its own copy of the batch: a caller that edits "
                        + "its list after the call changes nothing")]
    public void The_batch_is_copied()
    {
        var registry = Registry();
        var batch = new List<McpEventTypeChange> { McpEventTypeChange.Add(Type("first")) };

        registry.Apply(batch);
        batch.Add(McpEventTypeChange.Add(Type("second")));

        Assert.Equal(["first"], Names(registry.Snapshot()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC5] a registry with no signal still takes types, and a null argument is "
                        + "refused")]
    public void No_signal_and_null_arguments()
    {
        var registry = new InMemoryMcpEventTypeRegistry(() => McpEventDelivery.Poll);

        Assert.Equal(1, registry.Add(Type("quiet")));
        Assert.Throws<ArgumentNullException>(() => registry.Apply(null!));
        Assert.Throws<ArgumentNullException>(() => McpEventTypeChange.Add(null!));
        Assert.Throws<ArgumentNullException>(() => new InMemoryMcpEventTypeRegistry(null!));
    }
}
