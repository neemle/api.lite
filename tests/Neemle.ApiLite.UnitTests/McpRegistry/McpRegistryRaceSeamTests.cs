using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// AC10 (b): two writers are interleaved through the registry's yield-point seam, with gates the test controls. No
// sleep and no timing: writer A is held after it validated and before it published, writer B runs to the end, and
// then A is released. The 60 second bound on a wait is only there so that a broken test fails instead of hanging.
public class McpRegistryRaceSeamTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    [Fact(DisplayName = "writer A validated Add(x) and is held; writer B completes Add(x); A is released and is "
                        + "REFUSED as a duplicate because it re-validates against the new snapshot")]
    public async Task A_held_writer_is_revalidated_against_the_state_that_overtook_it()
    {
        var registry = Registry();
        using var held = HoldTheFirstWriter(registry);

        var writerA = Task.Factory.StartNew(
            () => registry.Add(Tool("runtime.x", "from A")), TaskCreationOptions.LongRunning);
        Assert.True(held.AtSeam.Wait(Bound));
        registry.Add(Tool("runtime.x", "from B"));
        held.Release.Set();

        await Assert.ThrowsAsync<McpRegistryException>(() => writerA);
        Assert.Equal(1, registry.Version);
        Assert.Equal("from B", registry.Snapshot().Added["runtime.x"].Spec.Description);
    }

    [Fact(DisplayName = "two writers that both pass validation and replace the same name are BOTH applied, one after "
                        + "the other: Version rises by two and the last one to publish stands")]
    public async Task A_held_writer_that_is_still_valid_publishes_on_top_of_the_one_that_overtook_it()
    {
        var registry = Registry();
        using var held = HoldTheFirstWriter(registry);

        var writerA = Task.Factory.StartNew(
            () => registry.Replace(Replacement("base.alpha", "from A")), TaskCreationOptions.LongRunning);
        Assert.True(held.AtSeam.Wait(Bound));
        registry.Replace(Replacement("base.alpha", "from B"));
        Assert.Equal(1, registry.Version);
        held.Release.Set();

        Assert.Equal(2, await writerA);
        Assert.Equal(2, registry.Version);
        Assert.Equal("from A", registry.Snapshot().Replaced["base.alpha"].Spec.Description);
    }

    [Fact(DisplayName = "a held writer whose name was removed meanwhile is refused too: a Replace of a name that "
                        + "Remove took in the meantime does not resurrect it")]
    public async Task A_held_replace_does_not_resurrect_a_name_removed_meanwhile()
    {
        var registry = Registry();
        using var held = HoldTheFirstWriter(registry);

        var writerA = Task.Factory.StartNew(
            () => registry.Replace(Replacement("base.alpha", "from A")), TaskCreationOptions.LongRunning);
        Assert.True(held.AtSeam.Wait(Bound));
        registry.Remove("base.alpha");
        held.Release.Set();

        await Assert.ThrowsAsync<McpRegistryException>(() => writerA);
        Assert.Equal(["base.zeta"], NamesOf(registry.Snapshot()));
        Assert.Equal(1, registry.Version);
    }

    // Installs the seam on the registry: the FIRST writer to reach it announces itself and waits for the release; every
    // later one passes straight through.
    private static Held HoldTheFirstWriter(InMemoryMcpToolRegistry registry)
    {
        var held = new Held();
        var arrivals = 0;
        registry.BeforePublish = () =>
        {
            if (Interlocked.Increment(ref arrivals) != 1) return;
            held.AtSeam.Set();
            Assert.True(held.Release.Wait(Bound));
        };
        return held;
    }
}
