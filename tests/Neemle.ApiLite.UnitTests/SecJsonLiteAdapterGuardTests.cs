using System.Text;
using System.Text.Json;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse at the json.lite adapters themselves, called directly, so the guard in each adapter is
// tested without the request reader that normally refuses the same text first: an object-valued, configured-map or
// object-typed member whose text is not valid (bytes that are not UTF-8, a lone surrogate escape) is a JsonException,
// never an InvalidOperationException from a later GetString.
[Trait("Layer", "Unit")]
public sealed class SecJsonLiteAdapterGuardTests
{
    private static readonly string U = "\\" + "u";

    private static readonly byte[] Bad = [0xC3, 0x28];

    public static TheoryData<string, int> Texts()
    {
        var data = new TheoryData<string, int>();
        foreach (var adapter in new[] { "map", "place", "object" })
            for (var shape = 0; shape < 4; shape++) data.Add(adapter, shape);
        return data;
    }

    private static byte[] Body(int shape) => shape switch
    {
        0 => [.. Encoding.ASCII.GetBytes("{\"k"), .. Bad, .. Encoding.ASCII.GetBytes("\":\"v\"}")],
        1 => [.. Encoding.ASCII.GetBytes("{\"k\":\"v"), .. Bad, .. Encoding.ASCII.GetBytes("\"}")],
        2 => Encoding.ASCII.GetBytes("{\"k" + U + "d800\":\"v\"}"),
        _ => Encoding.ASCII.GetBytes("{\"k\":\"v" + U + "dc00\"}"),
    };

    [Theory(DisplayName = "[SEC][UC-013] each adapter refuses text that is not valid (invalid UTF-8 or a lone "
                          + "surrogate escape, in a key or a value) with a JsonException, called on its own")]
    [MemberData(nameof(Texts))]
    public void An_adapter_refuses_text_that_is_not_valid(string adapter, int shape)
    {
        var bytes = Body(shape);

        Assert.ThrowsAny<JsonException>(() => Read(adapter, bytes));
    }

    public static TheoryData<string> Adapters => new() { "map", "place", "object" };

    [Theory(DisplayName = "[SEC][UC-013] each adapter reads a well-formed object, so the refusals above are the text "
                          + "check")]
    [MemberData(nameof(Adapters))]
    public void An_adapter_reads_a_well_formed_object(string adapter)
    {
        var read = Read(adapter, Encoding.UTF8.GetBytes("{\"k\":\"v\"}"));

        Assert.NotNull(read);
    }

    private static object? Read(string adapter, byte[] bytes)
    {
        var reader = new Utf8JsonReader(bytes);
        reader.Read();
        return adapter switch
        {
            "map" => JsonLiteAdapters.ReadConfiguredFieldMap(ref reader, JsonLiteReadOptions.Default),
            "place" => JsonLiteAdapters.ReadFieldObjectValue(ref reader, JsonLiteReadOptions.Default),
            _ => JsonLiteAdapters.ReadObject(ref reader, JsonLiteReadOptions.Default),
        };
    }
}
