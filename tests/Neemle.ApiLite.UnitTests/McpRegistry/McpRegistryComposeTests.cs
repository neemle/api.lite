using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

public class McpRegistryComposeTests
{
    [Fact(DisplayName = "output schemas compose: a replacement's schema wins, a replacement without one keeps the "
                        + "generated tool's, and a runtime tool's schema is added")]
    public void Output_schemas_follow_the_overlay()
    {
        var registry = Registry();
        var schemas = new Dictionary<string, string> { ["base.alpha"] = "{\"a\":1}", ["base.zeta"] = "{\"z\":1}" };
        registry.Replace(Replacement("base.alpha", "replaced", "{\"a\":2}"));
        registry.Replace(Replacement("base.zeta", "replaced"));
        registry.Add(Tool("runtime.one", output: "{\"r\":1}"));
        registry.Add(Tool("runtime.two"));

        var composed = registry.Snapshot().ComposeOutputSchemas(Base, schemas);

        Assert.Equal("{\"a\":2}", composed["base.alpha"]);
        Assert.Equal("{\"z\":1}", composed["base.zeta"]);
        Assert.Equal("{\"r\":1}", composed["runtime.one"]);
        Assert.False(composed.ContainsKey("runtime.two"));
        Assert.Equal("{\"a\":1}", schemas["base.alpha"]);
    }

    [Fact(DisplayName = "a runtime tool that comes to share a name with a generated tool (the generated catalogue "
                        + "moved under the registry) never shadows it: the generated tool stands, listed once")]
    public void A_runtime_name_that_a_later_base_takes_does_not_shadow_the_generated_tool()
    {
        var generated = new List<McpToolSpec>();
        var registry = new InMemoryMcpToolRegistry(() => generated);
        registry.Add(Tool("shared.name", "runtime", output: "{\"r\":1}"));
        generated.Add(Spec("shared.name", "generated"));

        var composed = registry.Snapshot().Compose(generated);
        var schemas = registry.Snapshot().ComposeOutputSchemas(generated, new Dictionary<string, string>());

        Assert.Equal("generated", composed.Single().Description);
        Assert.Empty(schemas);
    }

    [Fact(DisplayName = "the base catalogue is read through its delegate at each attempt, so a name it gained is "
                        + "refused")]
    public void The_base_catalogue_is_read_at_each_attempt()
    {
        var generated = new List<McpToolSpec>();
        var registry = new InMemoryMcpToolRegistry(() => generated);
        registry.Add(Tool("late.name"));
        Assert.Equal(1, registry.Version);

        generated.Add(Spec("other.name", "generated"));
        Refusal(() => registry.Add(Tool("other.name")));
        registry.Add(Tool("fresh.name"));

        Assert.Equal(2, registry.Version);
    }
}
