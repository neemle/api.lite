using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// AC10 (a): the operations on a name that is not there, or no longer there. Each refusal leaves Version unchanged.
public class McpRegistryNegativeTests
{
    [Fact(DisplayName = "Replace of a name that is neither a runtime tool nor a generated tool is refused naming it")]
    public void Replace_of_an_unknown_name_is_refused()
    {
        var registry = Registry();

        var refusal = Refusal(() => registry.Replace(Replacement("nobody.knows", "x")));

        Assert.Contains("nobody.knows", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, registry.Version);
    }

    [Fact(DisplayName = "Remove of an unknown name is refused naming it, and writes no tombstone")]
    public void Remove_of_an_unknown_name_is_refused_and_leaves_no_tombstone()
    {
        var registry = Registry();

        var refusal = Refusal(() => registry.Remove("nobody.knows"));

        Assert.Contains("nobody.knows", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, registry.Version);
        Assert.Empty(registry.Snapshot().Removed);
        Assert.Same(Base, registry.Snapshot().Compose(Base));
    }

    [Fact(DisplayName = "Remove of a null, an empty or a blank name is refused")]
    public void Remove_of_no_name_is_refused()
    {
        var registry = Registry();

        Refusal(() => registry.Remove(null!));
        Refusal(() => registry.Remove(""));
        Refusal(() => registry.Remove("  "));

        Assert.Equal(0, registry.Version);
    }

    [Fact(DisplayName = "Remove of the same runtime name twice: the second is refused, Version moves once")]
    public void A_runtime_name_is_removed_once()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one"));
        registry.Remove("runtime.one");

        Refusal(() => registry.Remove("runtime.one"));

        Assert.Equal(2, registry.Version);
        Assert.Empty(registry.Snapshot().Removed);
    }

    [Fact(DisplayName = "Remove of the same generated name twice: the second is refused")]
    public void A_generated_name_is_removed_once()
    {
        var registry = Registry();
        registry.Remove("base.alpha");

        Refusal(() => registry.Remove("base.alpha"));

        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "Add of a runtime name after its Remove succeeds")]
    public void A_removed_runtime_name_can_be_added_again()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one", "first"));
        registry.Remove("runtime.one");

        registry.Add(Tool("runtime.one", "again"));

        Assert.Equal("again", registry.Snapshot().Added["runtime.one"].Spec.Description);
        Assert.Equal(3, registry.Version);
    }

    [Fact(DisplayName = "Replace of a name that Remove tombstoned is refused, and Add of it is refused too")]
    public void A_tombstoned_generated_name_can_neither_be_replaced_nor_added()
    {
        var registry = Registry();
        registry.Remove("base.alpha");

        var replace = Refusal(() => registry.Replace(Replacement("base.alpha", "x")));
        var add = Refusal(() => registry.Add(Tool("base.alpha")));

        Assert.Contains("base.alpha", replace.Message, StringComparison.Ordinal);
        Assert.Contains("base.alpha", add.Message, StringComparison.Ordinal);
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "Replace of a generated name twice keeps the last replacement")]
    public void A_generated_tool_can_be_replaced_again()
    {
        var registry = Registry();
        registry.Replace(Replacement("base.alpha", "one"));

        registry.Replace(Replacement("base.alpha", "two"));

        Assert.Equal("two", registry.Snapshot().Replaced["base.alpha"].Spec.Description);
        Assert.Equal(2, registry.Version);
    }

    [Fact(DisplayName = "the change factories refuse a null tool, and a Remove change carries only its name")]
    public void Change_factories_guard_their_input()
    {
        Assert.Throws<ArgumentNullException>(() => McpToolChange.Add(null!));
        Assert.Throws<ArgumentNullException>(() => McpToolChange.Replace(null!));
        var remove = McpToolChange.Remove("x");
        Assert.Equal(McpToolChangeKind.Remove, remove.Kind);
        Assert.Null(remove.Tool);
        Assert.Equal("x", remove.Name);
    }
}
