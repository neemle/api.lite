using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// One worker of the disjoint-names test: a fixed sequence of steps on its own names, and the state of its names after
// each step (the replay), computed up front with no registry at all.
internal sealed class WorkerSequence
{
    private const int Names = 5;
    private readonly string prefix;
    private readonly List<McpToolChange> steps = [];
    private readonly List<string> states = [""];

    private WorkerSequence(int worker)
    {
        prefix = $"w{worker}.";
        var live = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var step = 0; step < 500; step++)
        {
            var name = $"{prefix}{step % Names}";
            var change = Next(live, name, step);
            steps.Add(change);
            states.Add(Describe(live));
        }
    }

    internal string FinalState => states[^1];

    internal static WorkerSequence Replay(int worker) => new(worker);

    internal void Run(InMemoryMcpToolRegistry registry)
    {
        foreach (var change in steps) registry.Apply([change]);
    }

    // The state of this worker's names in a snapshot, written the way the replay writes it.
    internal string StateIn(McpToolSnapshot snapshot) => Describe(snapshot.Added
        .Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal))
        .ToDictionary(x => x.Key, x => x.Value.Spec.Description));

    // The first position at or after from where the replay holds this state (0 is before the first step): a worker's
    // own steps only move forward, so a snapshot that holds an earlier state than one already seen fails here too.
    internal int Reach(string state, int from)
    {
        for (var i = from; i < states.Count; i++)
            if (states[i] == state) return i;
        Assert.Fail($"{prefix}: no state of the sequence from position {from} on is: {state}");
        return from;
    }

    private static McpToolChange Next(SortedDictionary<string, string> live, string name, int step)
    {
        var description = $"step {step}";
        if (!live.ContainsKey(name))
        {
            live[name] = description;
            return McpToolChange.Add(Tool(name, description));
        }

        if (step % 3 == 0)
        {
            live.Remove(name);
            return McpToolChange.Remove(name);
        }

        live[name] = description;
        return McpToolChange.Replace(Tool(name, description));
    }

    private static string Describe(IReadOnlyDictionary<string, string> live) =>
        string.Join(';', live.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));
}
