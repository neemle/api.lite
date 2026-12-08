using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// The registry owns what it publishes: a host that keeps a builder list and edits it after registering, or while the
// registry is between validating and publishing, changes nothing that was validated and published.
public class McpRegistryOwnershipTests
{
    [Fact(DisplayName = "a host that edits its argument list and its SatisfiedBy list after Apply does not change "
                        + "the published tool")]
    public void Editing_the_callers_lists_after_an_add_changes_nothing_published()
    {
        var registry = Registry();
        var (args, satisfied) = Builders();

        registry.Add(ToolOver("runtime.one", args));
        satisfied.Add("injected");
        args[0] = new McpToolArgumentSpec("replaced", "string", false, null);
        args.Add(new McpToolArgumentSpec("extra", "string", false, null));

        var published = registry.Snapshot().Added["runtime.one"].Spec.Args;
        Assert.Equal("id", published.Single().Name);
        Assert.Equal(["thingId"], published.Single().SatisfiedBy);
        Assert.NotSame(args, published);
    }

    [Fact(DisplayName = "the same for a spec that replaces a generated tool")]
    public void Editing_the_callers_lists_after_a_replace_changes_nothing_published()
    {
        var registry = Registry();
        var (args, satisfied) = Builders();
        var spec = new McpToolSpec("base.alpha", "replaced", args);

        registry.Replace(new McpRuntimeTool(spec, null, null, null));
        satisfied.Clear();
        args.Clear();

        var published = registry.Snapshot().Replaced["base.alpha"].Spec.Args;
        Assert.Equal("id", published.Single().Name);
        Assert.Equal(["thingId"], published.Single().SatisfiedBy);
    }

    [Fact(DisplayName = "an edit made while the registry holds a validated tool before publishing it does not reach "
                        + "the published tool: what was checked is what is published")]
    public void Editing_the_callers_lists_between_validation_and_publication_changes_nothing_published()
    {
        var registry = Registry();
        var (args, _) = Builders();
        registry.BeforePublish = () => args.Add(new McpToolArgumentSpec("id", "string", false, null));

        registry.Add(ToolOver("runtime.one", args));

        Assert.Single(registry.Snapshot().Added["runtime.one"].Spec.Args);
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "a retry publishes the ORIGINAL batch: the hook forces a compare-and-swap retry and clears "
                        + "the caller's list, and the change is still applied")]
    public void A_retry_works_from_the_batch_as_it_was_when_apply_started()
    {
        var registry = Registry();
        var batch = new List<McpToolChange> { McpToolChange.Add(Tool("runtime.mine")) };
        var attempts = 0;
        registry.BeforePublish = () =>
        {
            if (++attempts != 1) return;
            batch.Clear();
            registry.Add(Tool("runtime.other"));
        };

        var version = registry.Apply(batch);

        Assert.Equal(3, attempts);
        Assert.Equal(2, version);
        Assert.Equal(["base.alpha", "base.zeta", "runtime.mine", "runtime.other"], NamesOf(registry.Snapshot()));
    }

    private static (List<McpToolArgumentSpec> Args, List<string> Satisfied) Builders()
    {
        var satisfied = new List<string> { "thingId" };
        var args = new List<McpToolArgumentSpec> { new("id", "string", true, null, SatisfiedBy: satisfied) };
        return (args, satisfied);
    }

    private static McpRuntimeTool ToolOver(string name, List<McpToolArgumentSpec> args) =>
        Tool(name) with { Spec = new McpToolSpec(name, "d", args) };
}
