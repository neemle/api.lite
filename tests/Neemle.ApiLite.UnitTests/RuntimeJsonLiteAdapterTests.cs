using System.Collections;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the json.lite adapters of this package, the HTTP helpers and the result that sit
// on a codec, and the configured-field map types, called with a codec registered for a type of this file.
[Trait("Layer", "Unit")]
public sealed class RuntimeJsonLiteAdapterTests
{
    private sealed record Probe(int N);

    private delegate T Read<out T>(ref Utf8JsonReader reader);

    static RuntimeJsonLiteAdapterTests() =>
        JsonCodec<Probe>.Register(
            (writer, value) => writer.WriteNumberValue(value.N),
            (ref Utf8JsonReader reader, JsonLiteReadOptions options) =>
            {
                if (reader.TokenType == JsonTokenType.Null) return null!;
                if (reader.TokenType != JsonTokenType.Number) throw JsonLiteRead.Fail(ref reader, "not a number");
                return new Probe(reader.GetInt32());
            });

    private static T Run<T>(string json, Read<T> read)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();
        return read(ref reader);
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static int IntRead(ref Utf8JsonReader reader, JsonLiteReadOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? options.NumbersFromStrings ? int.Parse(reader.GetString()!) : throw new JsonLiteException("a string")
            : reader.GetInt32();

    private static void IntWrite(Utf8JsonWriter writer, int value) => writer.WriteNumberValue(value);

    private static JsonLiteReadOptions? seen;

    private static int Remember(ref Utf8JsonReader reader, JsonLiteReadOptions options)
    {
        seen = options;
        return 1;
    }

    private static readonly JsonLiteReadOptions Strict = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonLiteReadOptions Loose =
        new() { PropertyNameCaseInsensitive = true, NumbersFromStrings = true };

    private static Clearable<int> ReadC(string json, JsonLiteReadOptions options, JsonReadHandler<int> read) =>
        Run(json, (ref Utf8JsonReader r) => JsonLiteAdapters.ReadClearable(ref r, options, read));

    private static StrictNumeric<int> ReadS(string json, JsonLiteReadOptions options, JsonReadHandler<int> read) =>
        Run(json, (ref Utf8JsonReader r) => JsonLiteAdapters.ReadStrictNumeric(ref r, options, read));

    private static Optional<int> ReadO(string json) =>
        Run(json, (ref Utf8JsonReader r) => JsonLiteAdapters.ReadOptional(ref r, Strict, IntRead));

    private static string WriteO(Optional<string> value) =>
        Write(w => JsonLiteAdapters.WriteOptional(w, value, (o, v) => o.WriteStringValue(v)));

    private static string WriteC(Clearable<int> value) =>
        Write(w => JsonLiteAdapters.WriteClearable(w, value, IntWrite));

    private static string WriteS(StrictNumeric<int> value) =>
        Write(w => JsonLiteAdapters.WriteStrictNumeric(w, value, IntWrite));

    [Fact(DisplayName = "a Clearable is written as its value, the empty string or null, and read back the same way")]
    public void Clearable_round_trips()
    {
        Assert.Equal("5", WriteC(Clearable<int>.Of(5)));
        Assert.Equal("\"\"", WriteC(Clearable<int>.Cleared));
        Assert.Equal("null", WriteC(Clearable<int>.Unchanged));

        Assert.True(ReadC("null", Strict, IntRead).IsUnchanged);
        Assert.True(ReadC("\"\"", Strict, IntRead).IsCleared);
        Assert.Equal(5, ReadC("5", Strict, IntRead).Value);
        Assert.Equal(7, ReadC("\"7\"", Strict, IntRead).Value);
        Assert.Equal(8, ReadC("\"8\"", Loose, IntRead).Value);
    }

    [Fact(DisplayName = "a Clearable read from a string asks for numbers from strings and keeps the name case option")]
    public void Clearable_passes_its_options_on()
    {
        ReadC("\"7\"", Strict, Remember);
        var spelt = seen!;
        ReadC("7", Strict, Remember);
        var same = seen!;
        ReadC("\"7\"", Loose, Remember);

        Assert.True(spelt.NumbersFromStrings);
        Assert.True(spelt.PropertyNameCaseInsensitive);
        Assert.Same(Strict, same);
        Assert.Same(Loose, seen);
    }

    [Fact(DisplayName = "a StrictNumeric is written as its value, the empty string or null, read only from a number")]
    public void StrictNumeric_round_trips()
    {
        Assert.Equal("5", WriteS(StrictNumeric<int>.Of(5)));
        Assert.Equal("\"\"", WriteS(StrictNumeric<int>.Cleared));
        Assert.Equal("null", WriteS(StrictNumeric<int>.Unchanged));

        Assert.True(ReadS("null", Strict, IntRead).IsUnchanged);
        Assert.True(ReadS("\"\"", Strict, IntRead).IsCleared);
        Assert.Equal(5, ReadS("5", Strict, IntRead).Value);
        var refused = Assert.Throws<JsonLiteException>(() => ReadS("\"5\"", Strict, IntRead));
        Assert.Contains("Expected a JSON number, an empty string (clear) or null (unchanged).", refused.Message);
    }

    [Fact(DisplayName = "a StrictNumeric never lets its number be read from a string, and keeps the name case option")]
    public void StrictNumeric_passes_its_options_on()
    {
        ReadS("5", Loose, Remember);
        var narrowed = seen!;
        ReadS("5", Strict, Remember);

        Assert.False(narrowed.NumbersFromStrings);
        Assert.True(narrowed.PropertyNameCaseInsensitive);
        Assert.Same(Strict, seen);
    }

    [Fact(DisplayName = "an Optional is written as its value or null and read as null, or as the value it holds")]
    public void Optional_round_trips()
    {
        Assert.Equal("\"x\"", WriteO(Optional<string>.Of("x")));
        Assert.Equal("null", WriteO(Optional<string>.Of(null)));
        Assert.Equal("null", WriteO(Optional<string>.Absent));

        var nothing = ReadO("null");
        var some = ReadO("3");
        Assert.True(nothing.IsPresent);
        Assert.Equal(0, nothing.Value);
        Assert.True(some.IsPresent);
        Assert.Equal(3, some.Value);
    }

    [Fact(DisplayName = "a fragment value is written and read as the value it holds, and a missing one as null")]
    public void FragmentValue_round_trips()
    {
        Assert.Equal("4", Write(w => JsonLiteAdapters.WriteFragmentValue(w, McpFragmentValue.Of(4), IntWrite)));
        Assert.Equal("null", Write(w => JsonLiteAdapters.WriteFragmentValue<int>(w, null!, IntWrite)));

        var read = Run("6", (ref Utf8JsonReader r) => JsonLiteAdapters.ReadFragmentValue(ref r, Strict, IntRead));
        Assert.Equal(6, read.Get());
    }

    [Fact(DisplayName = "a configured-field map is written with its keys ordered and each value as what it holds")]
    public void ConfiguredFieldMap_is_written_in_key_order()
    {
        var json = JsonDocument.Parse("{\"x\":[1],\"y\":{\"p\":2}}").RootElement;
        var nested = ConfiguredFieldMap.From(new Dictionary<string, object?> { ["b"] = 2, ["a"] = 1L });
        var map = ConfiguredFieldMap.From(new Dictionary<string, object?>
        {
            ["z"] = "text", ["y"] = true, ["x"] = 1.5, ["w"] = 2.5f, ["v"] = 3.5m, ["u"] = 4, ["t"] = 5L,
            ["s"] = null, ["r"] = json, ["q"] = new FieldObjectValue([new("k", "v")]), ["p"] = nested,
            ["o"] = new[] { "a", "b" },
        });

        var written = Write(w => JsonLiteAdapters.WriteConfiguredFieldMap(w, map));

        Assert.Equal(
            "{\"o\":[\"a\",\"b\"],\"p\":{\"a\":1,\"b\":2},\"q\":{\"k\":\"v\"},\"r\":{\"x\":[1],\"y\":{\"p\":2}},"
            + "\"s\":null,\"t\":5,\"u\":4,\"v\":3.5,\"w\":2.5,\"x\":1.5,\"y\":true,\"z\":\"text\"}",
            written);
        Assert.Equal("null", Write(w => JsonLiteAdapters.WriteConfiguredFieldMap(w, null!)));
    }

    [Fact(DisplayName = "a value a configured field cannot hold is refused by the key that holds it")]
    public void ConfiguredFieldMap_refuses_a_foreign_value()
    {
        var map = ConfiguredFieldMap.From(new Dictionary<string, object?> { ["k"] = Guid.Empty });

        var refused = Assert.Throws<InvalidOperationException>(
            () => Write(w => JsonLiteAdapters.WriteConfiguredFieldMap(w, map)));
        var untyped = Assert.Throws<InvalidOperationException>(
            () => Write(w => JsonLiteAdapters.WriteObject(w, Guid.Empty)));

        Assert.StartsWith("The configured field 'k' holds a System.Guid, which is not a string", refused.Message);
        Assert.StartsWith("An object-typed value holds a System.Guid, which is not a string", untyped.Message);
    }

    [Fact(DisplayName = "a configured-field map is read with the admission of the MCP binder, null staying null")]
    public void ConfiguredFieldMap_is_read_through_the_binder()
    {
        static ConfiguredFieldMap ReadMap(string json) =>
            Run(json, (ref Utf8JsonReader r) => JsonLiteAdapters.ReadConfiguredFieldMap(ref r, Strict));

        var map = ReadMap("{\"a\":\"x\",\"b\":[\"y\"],\"c\":{\"k\":1},\"d\":2}");

        Assert.Null(ReadMap("null"));
        Assert.Equal(4, map.Count);
        Assert.Equal("x", map["a"]);
        Assert.Equal(2.0, map["d"]);
        var unreadable = Assert.Throws<JsonLiteException>(() => ReadMap("{\"a\":[1]}"));
        var notObject = Assert.Throws<JsonLiteException>(() => ReadMap("5"));
        Assert.Contains("value.a", unreadable.Message);
        Assert.StartsWith("value must be an object whose values are", notObject.Message);
    }

    [Fact(DisplayName = "an object value is written and read as its members, null staying null, refused with a reason")]
    public void FieldObjectValue_adapters()
    {
        static FieldObjectValue ReadValue(string json) =>
            Run(json, (ref Utf8JsonReader r) => JsonLiteAdapters.ReadFieldObjectValue(ref r, Strict));

        var value = ReadValue("{\"b\":true,\"a\":\"x\"}");

        Assert.Equal("{\"a\":\"x\",\"b\":true}", Write(w => JsonLiteAdapters.WriteFieldObjectValue(w, value)));
        Assert.Equal("null", Write(w => JsonLiteAdapters.WriteFieldObjectValue(w, null!)));
        Assert.Null(ReadValue("null"));
        var refused = Assert.Throws<JsonLiteException>(() => ReadValue("{\"a\":[]}"));
        Assert.Equal(
            "The object value was refused: member \"a\" is an array, and an object member must be a string, a number "
            + "or a boolean.", refused.Message);
    }

    [Fact(DisplayName = "an object-typed member is read as a JsonElement and written by what it holds")]
    public void Object_adapters()
    {
        var element = Run("{\"a\":1}", (ref Utf8JsonReader r) => JsonLiteAdapters.ReadObject(ref r, Strict));

        Assert.Null(Run("null", (ref Utf8JsonReader r) => JsonLiteAdapters.ReadObject(ref r, Strict)));
        Assert.Equal("{\"a\":1}", Assert.IsType<JsonElement>(element).GetRawText());
        Assert.Equal("{\"a\":1}", Write(w => JsonLiteAdapters.WriteObject(w, element)));
        Assert.Equal("null", Write(w => JsonLiteAdapters.WriteObject(w, null)));
        Assert.Equal("\"s\"", Write(w => JsonLiteAdapters.WriteObject(w, "s")));
    }

    private static DefaultHttpContext Body(string text, byte[]? prefix = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(
            (prefix ?? Array.Empty<byte>()).Concat(Encoding.UTF8.GetBytes(text)).ToArray());
        return context;
    }

    [Fact(DisplayName = "the HTTP helpers read a body with or without a byte order mark and refuse the rest")]
    public async Task JsonLiteHttp_reads_and_writes_json()
    {
        var plain = await JsonLiteHttp.ReadBodyAsync<Probe>(Body("12").Request);
        var marked = await JsonLiteHttp.ReadBodyAsync<Probe>(Body("13", [0xEF, 0xBB, 0xBF]).Request);

        Assert.Equal(new Probe(12), plain);
        Assert.Equal(new Probe(13), marked);
        await Assert.ThrowsAnyAsync<JsonException>(() => JsonLiteHttp.ReadBodyAsync<Probe>(Body("").Request));
        await Assert.ThrowsAnyAsync<JsonException>(() => JsonLiteHttp.ReadBodyAsync<Probe>(Body("\"x\"").Request));
        Assert.Equal("14", JsonLiteHttp.ToJson(new Probe(14)));
        Assert.Equal("15"u8.ToArray(), JsonLiteHttp.ToUtf8Json(new Probe(15)));
        Assert.Equal(new Probe(16), JsonLiteHttp.FromJson<Probe>("16"));
        Assert.Equal("application/json; charset=utf-8", JsonLiteHttp.ContentType);
    }

    [Fact(DisplayName = "TryFromJson decodes a text, answers false for a bad one and true for a JSON null")]
    public void JsonLiteHttp_tries_a_text()
    {
        Assert.True(JsonLiteHttp.TryFromJson<Probe>("17", out var value));
        Assert.Equal(new Probe(17), value);
        Assert.True(JsonLiteHttp.TryFromJson<Probe>("null", out value));
        Assert.Null(value);
        foreach (var bad in new[] { null, "", "  ", "{", "\"x\"", "[1,", "17 18" })
        {
            Assert.False(JsonLiteHttp.TryFromJson<Probe>(bad, out value), bad);
            Assert.Null(value);
        }
    }

    [Fact(DisplayName = "a JsonLiteResult writes the codec's JSON with the json content type and the status given")]
    public async Task JsonLiteResult_writes_the_value()
    {
        async Task<(int Status, string Type, string Body)> Execute(JsonLiteResult<Probe> result, int status = 299)
        {
            var context = new DefaultHttpContext();
            context.Response.StatusCode = status;
            context.Response.Body = new MemoryStream();
            await result.ExecuteAsync(context);
            return (context.Response.StatusCode, context.Response.ContentType!,
                Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
        }

        var plain = await Execute(new JsonLiteResult<Probe>(new Probe(1)));
        var given = await Execute(new JsonLiteResult<Probe>(new Probe(2), 201));
        var result = new JsonLiteResult<Probe>(new Probe(3), 202);

        Assert.Equal((299, "application/json; charset=utf-8", "1"), plain);
        Assert.Equal((201, "application/json; charset=utf-8", "2"), given);
        Assert.Equal(new Probe(3), result.Value);
        Assert.Equal(new Probe(3), ((IValueHttpResult)result).Value);
        Assert.Equal(new Probe(3), ((IValueHttpResult<Probe>)result).Value);
        Assert.Equal(202, result.StatusCode);
        Assert.Null(new JsonLiteResult<Probe>(new Probe(4)).StatusCode);
        Assert.Equal("application/json; charset=utf-8", result.ContentType);
        await Assert.ThrowsAsync<ArgumentNullException>(() => result.ExecuteAsync(null!));
    }

    [Fact(DisplayName = "McpStructured writes a value through its codec and answers nothing for null")]
    public void McpStructured_writes_through_the_codec()
    {
        Assert.Null(McpStructured.Json<Probe>(null));
        Assert.Equal("8", McpStructured.Json(new Probe(8)));
    }

    [Fact(DisplayName = "a ConfiguredFieldMap built by a server is a read-only dictionary with no number tokens")]
    public void ConfiguredFieldMap_is_a_read_only_dictionary()
    {
        var source = new Dictionary<string, object?> { ["a"] = 1, ["b"] = "x" };
        var map = ConfiguredFieldMap.From(source);

        Assert.Same(map, ConfiguredFieldMap.From(map));
        Assert.Throws<ArgumentNullException>(() => ConfiguredFieldMap.From(null!));
        source["c"] = 3;
        Assert.Equal(2, map.Count);
        Assert.Equal(new[] { "a", "b" }, map.Keys);
        Assert.Equal(new object?[] { 1, "x" }, map.Values);
        Assert.Equal(1, map["a"]);
        Assert.True(map.ContainsKey("b"));
        Assert.False(map.ContainsKey("c"));
        Assert.True(map.TryGetValue("b", out var value));
        Assert.Equal("x", value);
        Assert.False(map.TryGetValue("c", out _));
        Assert.Equal(2, map.ToList().Count);
        var untyped = ((IEnumerable)map).GetEnumerator();
        Assert.True(untyped.MoveNext());
        Assert.Null(map.NumberTokenOf("a"));
    }

    [Fact(DisplayName = "a map built with an empty number table keeps no number token")]
    public void An_empty_number_table_keeps_no_token()
    {
        var map = new ConfiguredFieldMap(
            new Dictionary<string, object?> { ["n"] = 1.0 }, new Dictionary<string, NumericFieldLexeme>());

        Assert.Null(map.NumberTokenOf("n"));
    }

    [Fact(DisplayName = "a bound ConfiguredFieldMap keeps the written form of its numbers and of nothing else")]
    public void A_bound_map_keeps_number_tokens()
    {
        var args = JsonDocument.Parse("{\"m\":{\"n\":1.50,\"s\":\"x\"}}").RootElement;
        var none = JsonDocument.Parse("{\"m\":{\"s\":\"x\"}}").RootElement;

        Assert.True(McpArgs.TryConfiguredMap(args, "m", false, false, out var bound, out _));
        Assert.True(McpArgs.TryConfiguredMap(none, "m", false, false, out var plain, out _));

        var map = Assert.IsType<ConfiguredFieldMap>(bound);
        Assert.NotNull(map.NumberTokenOf("n"));
        Assert.Null(map.NumberTokenOf("s"));
        Assert.Null(map.NumberTokenOf("absent"));
        Assert.Null(((ConfiguredFieldMap)plain!).NumberTokenOf("s"));
    }

    private static Task<ConfiguredMapBody> ReadBody(string text, bool arrays = false) =>
        ConfiguredMapBody.ReadAsync(Body(text).Request, "c", arrays, false);

    [Fact(DisplayName = "ConfiguredMapBody tells an unreadable, absent, supplied and refused container apart")]
    public async Task ConfiguredMapBody_reads_a_request()
    {
        var unreadable = await ReadBody("");
        var broken = await ReadBody("{");
        var array = await ReadBody("[]");
        var absent = await ReadBody("{}");
        var nulled = await ReadBody("{\"c\":null}");
        var supplied = await ReadBody("{\"c\":{\"k\":\"v\"}}");
        var refused = await ReadBody("{\"c\":{\"k\":[1]}}");
        var refusedArray = await ReadBody("{\"c\":{\"k\":[1]}}", arrays: true);

        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, unreadable.Status);
        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, broken.Status);
        Assert.Equal(ConfiguredMapBodyStatus.NotAnObject, array.Status);
        Assert.Equal(ConfiguredMapBodyStatus.Absent, absent.Status);
        Assert.Equal(ConfiguredMapBodyStatus.Absent, nulled.Status);
        Assert.Null(absent.Value);
        Assert.Equal(ConfiguredMapBodyStatus.Supplied, supplied.Status);
        Assert.Equal("v", supplied.Value!["k"]);
        Assert.Null(supplied.Refusal);
        Assert.Equal(ConfiguredMapBodyStatus.Refused, refused.Status);
        Assert.StartsWith("Non-scalar map value: 'c.k' is an array.", refused.Refusal);
        Assert.Null(refused.Value);
        Assert.Equal(ConfiguredMapBodyStatus.Refused, refusedArray.Status);
        Assert.StartsWith("Unusable configured array value: 'c.k'", refusedArray.Refusal);
        await Assert.ThrowsAsync<ArgumentNullException>(() => ConfiguredMapBody.ReadAsync(null!, "c", false, false));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => ConfiguredMapBody.ReadAsync(Body("{}").Request, null!, false, false));
    }
}
