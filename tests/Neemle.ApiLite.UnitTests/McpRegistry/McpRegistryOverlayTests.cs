using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

public class McpRegistryOverlayTests
{
    [Fact(DisplayName = "Add lists the tool in ordinal order of name, Remove takes it out again, and a snapshot taken "
                        + "before a mutation never changes")]
    public void Add_and_remove_change_the_composed_catalogue_and_an_old_snapshot_stays()
    {
        var registry = Registry();
        var before = registry.Snapshot();

        registry.Add(Tool("Runtime.Upper"));
        registry.Add(Tool("runtime.lower"));
        var withBoth = registry.Snapshot();
        registry.Remove("runtime.lower");

        Assert.Equal(["Runtime.Upper", "base.alpha", "base.zeta", "runtime.lower"], NamesOf(withBoth));
        Assert.Equal(["Runtime.Upper", "base.alpha", "base.zeta"], NamesOf(registry.Snapshot()));
        Assert.Equal(Base, before.Compose(Base));
        Assert.Equal(0, before.Version);
        Assert.Equal(2, withBoth.Version);
    }

    [Fact(DisplayName = "Replace of a generated tool shows the new description and argument schema in the composed "
                        + "catalogue, and the generated list is left as it was")]
    public void Replace_of_a_generated_tool_changes_its_published_text_and_schema()
    {
        var registry = Registry();
        var held = registry.Snapshot();
        var args = new McpToolArgumentSpec(
            "id", "string", true, null, Schema: "\"type\":\"string\",\"format\":\"uuid\"");

        registry.Replace(new McpRuntimeTool(Spec("base.alpha", "new alpha text", args), null, null, null));

        var alpha = registry.Snapshot().Compose(Base).Single(x => x.Name == "base.alpha");
        Assert.Equal("new alpha text", alpha.Description);
        Assert.Equal("\"type\":\"string\",\"format\":\"uuid\"", alpha.Args.Single().Schema);
        Assert.Equal("generated alpha", Base.Single(x => x.Name == "base.alpha").Description);
        Assert.Equal("generated alpha", held.Compose(Base).Single(x => x.Name == "base.alpha").Description);
    }

    [Fact(DisplayName = "Replace of a runtime tool swaps the whole entry, its handler included")]
    public async Task Replace_of_a_runtime_tool_swaps_the_whole_entry()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one", "first"));
        var second = new McpRuntimeTool(
            Spec("runtime.one", "second"), null, new McpToolSecurity(McpToolAccess.Authenticated),
            _ => Task.FromResult("second handler"));

        registry.Replace(second);

        var entry = registry.Snapshot().Added["runtime.one"];
        Assert.Equal("second", entry.Spec.Description);
        Assert.Equal(McpAccessKind.Authenticated, entry.Security!.Access.Kind);
        Assert.Equal("second handler", await entry.Handler!(null!));
    }

    [Fact(DisplayName = "an EMPTY overlay composes to the very list instance of the base, even when that list is "
                        + "not in ordinal order, and the same for the output schemas")]
    public void An_empty_overlay_returns_the_base_instance_itself()
    {
        var registry = Registry();
        var schemas = new Dictionary<string, string> { ["base.alpha"] = "{}" };

        Assert.Same(Base, registry.Snapshot().Compose(Base));
        Assert.Same(schemas, registry.Snapshot().ComposeOutputSchemas(Base, schemas));
        Assert.Equal("base.zeta", registry.Snapshot().Compose(Base)[0].Name);
    }

    [Fact(DisplayName = "an overlay that is empty again after a Remove of its only entry composes to the base "
                        + "instance again")]
    public void An_overlay_emptied_again_is_the_base_instance_again()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one"));
        registry.Remove("runtime.one");

        Assert.True(registry.Snapshot().IsEmpty);
        Assert.Same(Base, registry.Snapshot().Compose(Base));
        Assert.Equal(2, registry.Version);
    }

    [Fact(DisplayName = "Add of the name of a generated tool is refused naming the tool, and Replace is the way")]
    public void Add_of_a_generated_name_is_refused_naming_the_tool()
    {
        var registry = Registry();

        var refusal = Refusal(() => registry.Add(Tool("base.alpha")));

        Assert.Contains("base.alpha", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(0, registry.Version);
        registry.Replace(Replacement("base.alpha", "replaced"));
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "a duplicate runtime name is refused naming the tool")]
    public void A_duplicate_runtime_name_is_refused()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one"));

        var refusal = Refusal(() => registry.Add(Tool("runtime.one", "again")));

        Assert.Contains("runtime.one", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("runtime tool", registry.Snapshot().Added["runtime.one"].Spec.Description);
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "Remove of a generated tool is a tombstone: Compose omits it, and so do the output schemas")]
    public void Remove_of_a_generated_tool_tombstones_it()
    {
        var registry = Registry();
        var schemas = new Dictionary<string, string> { ["base.alpha"] = "{}", ["base.zeta"] = "{\"a\":1}" };

        registry.Remove("base.alpha");

        Assert.Equal(["base.zeta"], NamesOf(registry.Snapshot()));
        Assert.Equal(["base.zeta"], registry.Snapshot().ComposeOutputSchemas(Base, schemas).Keys);
        Assert.Contains("base.alpha", registry.Snapshot().Removed);
    }

    [Fact(DisplayName = "Remove of a generated tool that was replaced drops the replacement and keeps the tombstone")]
    public void Remove_of_a_replaced_generated_tool_leaves_only_the_tombstone()
    {
        var registry = Registry();
        registry.Replace(Replacement("base.alpha", "replaced"));

        registry.Remove("base.alpha");

        Assert.Empty(registry.Snapshot().Replaced);
        Assert.Contains("base.alpha", registry.Snapshot().Removed);
    }

    [Fact(DisplayName = "a snapshot cannot be changed by a caller that casts its collections")]
    public void A_snapshot_refuses_mutation_through_a_cast()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one"));
        registry.Remove("base.alpha");
        var snapshot = registry.Snapshot();

        Assert.Throws<NotSupportedException>(
            () => ((IDictionary<string, McpRuntimeTool>)snapshot.Added).Add("x", Tool("x")));
        Assert.Throws<NotSupportedException>(() => ((ISet<string>)snapshot.Removed).Add("x"));
        Assert.Equal(["runtime.one"], snapshot.Added.Keys);
    }

    [Fact(DisplayName = "the registry and the snapshot refuse a null where a list or a tool is expected")]
    public void Nulls_are_refused_up_front()
    {
        var registry = Registry();

        Assert.Throws<ArgumentNullException>(() => new InMemoryMcpToolRegistry(null!));
        Assert.Throws<ArgumentNullException>(() => registry.Add(null!));
        Assert.Throws<ArgumentNullException>(() => registry.Replace(null!));
        Assert.Throws<ArgumentNullException>(() => registry.Apply(null!));
        Assert.Throws<ArgumentNullException>(() => registry.Snapshot().Compose(null!));
        var none = new Dictionary<string, string>();
        Assert.Throws<ArgumentNullException>(() => registry.Snapshot().ComposeOutputSchemas(null!, none));
        Assert.Throws<ArgumentNullException>(() => registry.Snapshot().ComposeOutputSchemas(Base, null!));
    }
}
