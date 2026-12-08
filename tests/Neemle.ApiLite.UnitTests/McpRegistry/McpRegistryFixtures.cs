using Xunit;

namespace Neemle.ApiLite.Tests;

// The shared pieces of the registry tests: a fake base catalogue (the registry never sees a real host), small
// builders for entries, and the thread runner of the concurrency tests.
internal static class McpRegistryFixtures
{
    // One list instance for the whole run, so a test can tell "the same list" from "an equal list".
    internal static readonly IReadOnlyList<McpToolSpec> Base =
    [
        Spec("base.zeta", "generated zeta"),
        Spec("base.alpha", "generated alpha", new McpToolArgumentSpec("id", "string", true, null)),
    ];

    internal static McpToolSpec Spec(string name, string description, params McpToolArgumentSpec[] args) =>
        new(name, description, args);

    internal static McpToolSecurity Open() => new(McpToolAccess.Public);

    internal static McpRuntimeTool Tool(string name, string description = "runtime tool", string? output = null) =>
        new(Spec(name, description), output, Open(), _ => Task.FromResult("{}"));

    // A spec for a generated tool: no access and no handler, they stay the host's.
    internal static McpRuntimeTool Replacement(string name, string description, string? output = null) =>
        new(Spec(name, description), output, null, null);

    internal static InMemoryMcpToolRegistry Registry() => new(() => Base);

    internal static string[] NamesOf(McpToolSnapshot snapshot) =>
        [.. snapshot.Compose(Base).Select(x => x.Name)];

    // Runs every body on a thread of its own, released together by one barrier, and rethrows what any of them threw.
    // Dedicated threads, never the pool: the bodies wait for each other, and a starved pool would stall the barrier.
    internal static void RunTogether(params Action[] bodies)
    {
        using var barrier = new Barrier(bodies.Length);
        var failures = new List<Exception>();
        var threads = bodies.Select(body => new Thread(() =>
        {
            try
            {
                barrier.SignalAndWait();
                body();
            }
            catch (Exception e)
            {
                lock (failures) failures.Add(e);
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        if (failures.Count > 0) throw new AggregateException(failures);
    }

    internal static McpRegistryException Refusal(Action act) => Assert.Throws<McpRegistryException>(act);
}
