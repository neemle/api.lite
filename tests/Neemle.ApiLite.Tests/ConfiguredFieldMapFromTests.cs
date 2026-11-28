using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ConfiguredFieldMapFromTests
{
    [Fact(DisplayName = "From copies a server-built dictionary into a map that carries no number tokens and is not the source")]
    public void From_copies_and_carries_no_tokens()
    {
        var source = new Dictionary<string, object?> { ["zeta"] = 1d, ["alpha"] = "a", ["mid"] = null };

        var map = ConfiguredFieldMap.From(source);
        source["alpha"] = "changed";

        Assert.Equal(3, map.Count);
        Assert.Equal("a", map["alpha"]);
        Assert.Null(map["mid"]);
        Assert.Null(map.NumberTokenOf("zeta"));
    }

    [Fact(DisplayName = "From returns a bound map as it is, keeping the number tokens the binder recorded")]
    public void From_keeps_a_bound_map()
    {
        using var doc = JsonDocument.Parse("{\"fields\":{\"amount\":9007199254740993}}");
        Assert.True(McpArgs.TryConfiguredMap(doc.RootElement, "fields", false, out var value, out var error), error);
        var bound = Assert.IsType<ConfiguredFieldMap>(value);

        Assert.Same(bound, ConfiguredFieldMap.From(bound));
        Assert.NotNull(ConfiguredFieldMap.From(bound).NumberTokenOf("amount"));
    }

    [Fact(DisplayName = "a map made by From is written with its keys in ordinal order, whatever order it was built in")]
    public void From_map_is_written_in_ordinal_key_order()
    {
        var map = ConfiguredFieldMap.From(new Dictionary<string, object?>
        {
            ["b"] = true,
            ["a"] = new[] { "x", "y" },
            ["C"] = 2.5d,
        });
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) JsonLiteAdapters.WriteConfiguredFieldMap(writer, map);

        Assert.Equal("{\"C\":2.5,\"a\":[\"x\",\"y\"],\"b\":true}", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact(DisplayName = "From refuses a null dictionary")]
    public void From_refuses_null() =>
        Assert.Throws<ArgumentNullException>(() => ConfiguredFieldMap.From(null!));
}
