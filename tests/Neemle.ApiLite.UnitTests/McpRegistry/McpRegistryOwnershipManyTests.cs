using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

public class McpRegistryOwnershipManyTests
{
    [Fact(DisplayName = "every tool of a batch is owned, not only the first: the caller edits the lists of the later "
                        + "changes after Apply and nothing published changes")]
    public void Every_change_of_a_batch_is_copied()
    {
        var registry = Registry();
        var satisfied = Enumerable.Range(0, 3).Select(_ => new List<string> { "thingId" }).ToArray();
        var lists = satisfied.Select(s => new List<McpToolArgumentSpec>
        {
            new("id", "string", true, null, SatisfiedBy: s),
        }).ToArray();
        var batch = lists.Select((list, i) => McpToolChange.Add(
            Tool($"runtime.t{i}") with { Spec = new McpToolSpec($"runtime.t{i}", "d", list) })).ToArray();

        registry.Apply(batch);
        foreach (var list in lists) list.Add(new McpToolArgumentSpec("extra", "string", false, null));
        foreach (var s in satisfied) s.Add("injected");

        Assert.Equal(3, registry.Snapshot().Added.Count);
        foreach (var added in registry.Snapshot().Added.Values)
        {
            Assert.Equal("id", added.Spec.Args.Single().Name);
            Assert.Equal(["thingId"], added.Spec.Args.Single().SatisfiedBy);
        }
    }

    [Fact(DisplayName = "every argument of a tool is owned, not only the first: the caller edits the SatisfiedBy lists "
                        + "of the later arguments and the argument list after Add and nothing published changes")]
    public void Every_argument_of_a_tool_is_copied()
    {
        var registry = Registry();
        var satisfied = new List<List<string>> { new() { "a" }, new() { "b" }, new() { "c" } };
        var args = satisfied
            .Select((s, i) => new McpToolArgumentSpec($"arg{i}", "string", true, null, SatisfiedBy: s))
            .ToList();

        registry.Add(Tool("runtime.one") with { Spec = new McpToolSpec("runtime.one", "d", args) });
        args.Add(new McpToolArgumentSpec("late", "string", false, null));
        foreach (var s in satisfied) s.Add("injected");

        var published = registry.Snapshot().Added["runtime.one"].Spec.Args;
        Assert.Equal(["arg0", "arg1", "arg2"], published.Select(x => x.Name));
        Assert.Equal(["a", "b", "c"], published.Select(x => x.SatisfiedBy!.Single()));
    }
}
