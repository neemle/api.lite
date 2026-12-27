using System.Text;
using System.Text.Json;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class CodecAdapterTests
{
    private delegate T Reading<T>(ref Utf8JsonReader reader, JsonLiteReadOptions options);

    private static T Over<T>(string json, Reading<T> read)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        return read(ref reader, new JsonLiteReadOptions());
    }

    private static string Written(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a number that overflows its double or float is refused")]
    [InlineData("1e999")]
    [InlineData("-1e999")]
    public void An_overflowing_number_is_refused(string json)
    {
        Assert.ThrowsAny<JsonException>(() => Over<double>(json, JsonLiteAdapters.ReadDouble));
        Assert.ThrowsAny<JsonException>(() => Over<float>(json, JsonLiteAdapters.ReadSingle));
    }

    [Fact(DisplayName = "[SEC][APIL-208 AC15] 1e39 is a double and no float")]
    public void A_float_has_its_own_range()
    {
        Assert.Equal(1e39, Over<double>("1e39", JsonLiteAdapters.ReadDouble));
        Assert.ThrowsAny<JsonException>(() => Over<float>("1e39", JsonLiteAdapters.ReadSingle));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a JsonElement holding text that is not valid is refused")]
    [InlineData("\"\\ud800\"")]
    [InlineData("{\"a\":[\"\\udc00\"]}")]
    [InlineData("{\"\\ud800\":1}")]
    public void An_ill_formed_element_is_refused(string json) =>
        Assert.ThrowsAny<JsonException>(() => Over<JsonElement>(json, JsonLiteAdapters.ReadElement));

    [Fact(DisplayName = "[APIL-208 AC15] a finite number and a well-formed element are read and written back")]
    public void Readable_values_round_trip()
    {
        var element = Over<JsonElement>("{\"a\":1e999}", JsonLiteAdapters.ReadElement);

        Assert.Equal("{\"a\":1e999}", Written(w => JsonLiteAdapters.WriteElement(w, element)));
        var wide = Over<double>("1.5", JsonLiteAdapters.ReadDouble);
        var narrow = Over<float>("2.5", JsonLiteAdapters.ReadSingle);

        Assert.Equal("1.5", Written(w => JsonLiteAdapters.WriteDouble(w, wide)));
        Assert.Equal("2.5", Written(w => JsonLiteAdapters.WriteSingle(w, narrow)));
    }
}
