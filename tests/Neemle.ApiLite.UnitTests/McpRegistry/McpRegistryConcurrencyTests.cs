using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// AC6: concurrency without timing. Every group of threads is released by one barrier; each reader loops until the
// writers have all finished, so no sleep, no delay and no clock decide anything.
public class McpRegistryConcurrencyTests
{
    private const int Workers = 8;
    private const int Steps = 500;

    [Fact(DisplayName = "8 workers on disjoint names run 500 add/replace/remove steps each while a reader checks every "
                        + "snapshot: Version never falls, every snapshot is a state the workers' own sequences reach, "
                        + "and the final set is the replay of each sequence")]
    public void Disjoint_workers_leave_exactly_the_replay_of_their_own_sequences()
    {
        var registry = Registry();
        var replays = Enumerable.Range(0, Workers).Select(WorkerSequence.Replay).ToArray();
        var running = Workers;
        var seen = 0;
        var bodies = replays.Select(r => (Action)(() =>
        {
            try
            {
                r.Run(registry);
            }
            finally
            {
                Interlocked.Decrement(ref running);
            }
        })).ToList();
        bodies.Add(() => seen = ReadUntilDone(registry, replays, () => Volatile.Read(ref running) == 0));

        RunTogether([.. bodies]);

        Assert.True(seen > 0);
        Assert.Equal(Workers * Steps, registry.Version);
        foreach (var replay in replays) Assert.Equal(replay.FinalState, replay.StateIn(registry.Snapshot()));
    }

    [Fact(DisplayName = "two workers that Replace the SAME name 1000 times each: every snapshot holds exactly one of "
                        + "the two submitted entries, never a mix, and Version rises by one per success")]
    public void Two_writers_of_one_name_never_publish_a_mix()
    {
        var registry = Registry();
        var first = Replacement("base.alpha", "from first", "{\"first\":1}");
        var second = Replacement("base.alpha", "from second", "{\"second\":2}") with
        {
            Spec = Spec("base.alpha", "from second", new McpToolArgumentSpec("other", "string", false, null)),
        };
        var running = 2;
        var failures = 0;

        RunTogether(
            () => Write(registry, first, ref running),
            () => Write(registry, second, ref running),
            () => failures = ReadEntries(registry, first, second, () => Volatile.Read(ref running) == 0));

        Assert.Equal(0, failures);
        Assert.Equal(2000, registry.Version);
        var last = registry.Snapshot().Replaced["base.alpha"].Spec.Description;
        Assert.Contains(last, new[] { first.Spec.Description, second.Spec.Description });
    }

    [Fact(DisplayName = "a batch of 3 entries is seen by a reader loop either entirely or not at all, through 1000 "
                        + "adds and 1000 removes of it")]
    public void A_batch_is_seen_whole_or_not_at_all()
    {
        var registry = Registry();
        var adds = Enumerable.Range(0, 3).Select(i => McpToolChange.Add(Tool($"batch.{i}"))).ToArray();
        var removes = Enumerable.Range(0, 3).Select(i => McpToolChange.Remove($"batch.{i}")).ToArray();
        var running = 1;
        var partial = 0;

        RunTogether(
            () =>
            {
                try
                {
                    for (var i = 0; i < 1000; i++)
                    {
                        registry.Apply(adds);
                        registry.Apply(removes);
                    }
                }
                finally
                {
                    Volatile.Write(ref running, 0);
                }
            },
            () => partial = CountPartialBatches(registry, () => Volatile.Read(ref running) == 0));

        Assert.Equal(0, partial);
        Assert.Equal(2000, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    private static void Write(InMemoryMcpToolRegistry registry, McpRuntimeTool entry, ref int running)
    {
        try
        {
            for (var i = 0; i < 1000; i++) registry.Replace(entry);
        }
        finally
        {
            Interlocked.Decrement(ref running);
        }
    }

    // Reads snapshots until the writers are done, and once more after; returns how many broke a rule.
    private static int ReadEntries(
        InMemoryMcpToolRegistry registry, McpRuntimeTool first, McpRuntimeTool second, Func<bool> done)
    {
        var broken = 0;
        var lastVersion = 0L;
        bool last;
        do
        {
            last = done();
            var snapshot = registry.Snapshot();
            var entry = snapshot.Replaced.GetValueOrDefault("base.alpha");
            if (snapshot.Version < lastVersion) broken++;
            if (entry is not null && !Is(entry, first) && !Is(entry, second)) broken++;
            if ((entry is null) != (snapshot.Version == 0)) broken++;
            lastVersion = snapshot.Version;
        }
        while (!last);
        return broken;
    }

    // The registry publishes its own copy of an entry, so an entry is the submitted one by every field it carries.
    private static bool Is(McpRuntimeTool published, McpRuntimeTool submitted) =>
        published.Spec.Description == submitted.Spec.Description
        && published.OutputSchema == submitted.OutputSchema
        && published.Spec.Args.Select(x => x.Name).SequenceEqual(submitted.Spec.Args.Select(x => x.Name));

    private static int CountPartialBatches(InMemoryMcpToolRegistry registry, Func<bool> done)
    {
        var partial = 0;
        bool last;
        do
        {
            last = done();
            var count = registry.Snapshot().Added.Keys.Count(x => x.StartsWith("batch.", StringComparison.Ordinal));
            if (count is not (0 or 3)) partial++;
        }
        while (!last);
        return partial;
    }

    private static int ReadUntilDone(
        InMemoryMcpToolRegistry registry, WorkerSequence[] replays, Func<bool> done)
    {
        var observed = 0;
        var lastVersion = 0L;
        var positions = new int[replays.Length];
        bool last;
        do
        {
            last = done();
            var snapshot = registry.Snapshot();
            Assert.True(snapshot.Version >= lastVersion, "Version fell");
            lastVersion = snapshot.Version;
            for (var w = 0; w < replays.Length; w++)
                positions[w] = replays[w].Reach(replays[w].StateIn(snapshot), positions[w]);
            observed++;
        }
        while (!last);
        return observed;
    }
}
