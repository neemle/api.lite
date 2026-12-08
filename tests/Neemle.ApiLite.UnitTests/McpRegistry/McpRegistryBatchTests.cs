using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

public class McpRegistryBatchTests
{
    [Fact(DisplayName = "a batch with one invalid entry applies none of it: the valid entries before it are not "
                        + "published and Version stays")]
    public void A_batch_with_an_invalid_entry_applies_nothing()
    {
        var registry = Registry();
        var before = registry.Snapshot();
        var invalid = Tool("runtime.bad") with { Security = null };

        var batch = new[] { Tool("runtime.one"), Tool("runtime.two"), invalid }.Select(McpToolChange.Add).ToArray();

        var refusal = Refusal(() => registry.Apply(batch));

        Assert.Contains("runtime.bad", refusal.Message, StringComparison.Ordinal);
        Assert.Same(before, registry.Snapshot());
        Assert.Equal(0, registry.Version);
        Assert.Empty(registry.Snapshot().Added);
    }

    [Fact(DisplayName = "a batch applies in order against what its earlier entries left, and moves Version by exactly "
                        + "one")]
    public void A_batch_is_ordered_and_is_one_version_step()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.old"));

        var version = registry.Apply(
        [
            McpToolChange.Add(Tool("runtime.one", "first")),
            McpToolChange.Replace(Tool("runtime.one", "second")),
            McpToolChange.Remove("runtime.old"),
            McpToolChange.Remove("base.zeta"),
        ]);

        Assert.Equal(2, version);
        Assert.Equal("second", registry.Snapshot().Added["runtime.one"].Spec.Description);
        Assert.Equal(["base.alpha", "runtime.one"], NamesOf(registry.Snapshot()));
    }

    [Fact(DisplayName = "an entry that depends on an earlier one of the same batch is checked against it: a duplicate "
                        + "inside the batch is refused and nothing is applied")]
    public void A_duplicate_inside_one_batch_is_refused()
    {
        var registry = Registry();

        Refusal(() => registry.Apply([McpToolChange.Add(Tool("runtime.one")), McpToolChange.Add(Tool("runtime.one"))]));

        Assert.Equal(0, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    [Fact(DisplayName = "an empty batch changes nothing and publishes nothing: the Version and the snapshot stay")]
    public void An_empty_batch_is_a_no_op()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one"));
        var before = registry.Snapshot();

        var version = registry.Apply([]);

        Assert.Equal(1, version);
        Assert.Same(before, registry.Snapshot());
    }

    [Fact(DisplayName = "a missing change in a batch, or one of an unknown kind, is refused and applies nothing")]
    public void A_missing_or_unknown_change_is_refused()
    {
        var registry = Registry();
        var unknown = new McpToolChange((McpToolChangeKind)99, "runtime.one", Tool("runtime.one"));
        var noTool = new McpToolChange(McpToolChangeKind.Add, "runtime.one", null);

        Refusal(() => registry.Apply([McpToolChange.Add(Tool("runtime.a")), null!]));
        Refusal(() => registry.Apply([McpToolChange.Add(Tool("runtime.a")), unknown]));
        Refusal(() => registry.Apply([noTool]));
        Refusal(() => registry.Apply([new McpToolChange(McpToolChangeKind.Replace, "runtime.one", null)]));

        Assert.Equal(0, registry.Version);
    }

    [Fact(DisplayName = "the batch is copied when Apply starts: a caller that edits its list meanwhile changes "
                        + "nothing")]
    public void The_batch_is_read_once()
    {
        var registry = Registry();
        var batch = new List<McpToolChange> { McpToolChange.Add(Tool("runtime.one")) };
        registry.BeforePublish = () => batch.Add(McpToolChange.Add(Tool("runtime.sneaked")));

        registry.Apply(batch);

        Assert.Equal(["base.alpha", "base.zeta", "runtime.one"], NamesOf(registry.Snapshot()));
    }
}
