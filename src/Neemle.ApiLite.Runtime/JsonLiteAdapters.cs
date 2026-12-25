using System.Numerics;
using System.Text.Json;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// The json.lite adapters for the value types this package owns. The generator hands them to the embedded emitter, which
// calls them instead of expanding the type. Each reader is entered on the first token of the value and leaves the
// reader on its last token; each writer writes exactly one JSON value.
//
// Clearable<T> and StrictNumeric<T> carry three states on the wire the same way the MCP binders read them: an absent
// member or null is Unchanged, an empty string is Cleared, anything else is the value. They are written back the same
// way, so a value read is written as it was read. Clearable<T> also takes a value spelt as a string (a UUID, or "5" for
// a number); StrictNumeric<T> takes only a JSON number.
public static class JsonLiteAdapters
{
    public static void WriteClearable<T>(Utf8JsonWriter writer, Clearable<T> value, JsonWriteHandler<T> write) where T : struct
    {
        if (value.IsSet) write(writer, value.Value!.Value);
        else if (value.IsCleared) writer.WriteStringValue("");
        else writer.WriteNullValue();
    }

    public static Clearable<T> ReadClearable<T>(ref Utf8JsonReader reader, JsonLiteReadOptions options, JsonReadHandler<T> read)
        where T : struct
    {
        if (reader.TokenType == JsonTokenType.Null) return Clearable<T>.Unchanged;
        if (reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(""u8)) return Clearable<T>.Cleared;
        var spelt = reader.TokenType == JsonTokenType.String && !options.NumbersFromStrings
            ? new JsonLiteReadOptions { PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive, NumbersFromStrings = true }
            : options;
        return Clearable<T>.Of(read(ref reader, spelt));
    }

    public static void WriteOptional<T>(Utf8JsonWriter writer, Optional<T> value, JsonWriteHandler<T> write)
    {
        if (value.Value is null) writer.WriteNullValue();
        else write(writer, value.Value);
    }

    public static Optional<T> ReadOptional<T>(ref Utf8JsonReader reader, JsonLiteReadOptions options, JsonReadHandler<T> read) =>
        reader.TokenType == JsonTokenType.Null ? Optional<T>.Of(default) : Optional<T>.Of(read(ref reader, options));

    // An McpFragmentValue<T> is written and read as the T it holds.
    public static void WriteFragmentValue<T>(Utf8JsonWriter writer, McpFragmentValue<T> value, JsonWriteHandler<T> write)
    {
        if (value is null) writer.WriteNullValue();
        else write(writer, value.Get());
    }

    public static McpFragmentValue<T> ReadFragmentValue<T>(ref Utf8JsonReader reader, JsonLiteReadOptions options, JsonReadHandler<T> read) =>
        new(read(ref reader, options));

    public static void WriteStrictNumeric<T>(Utf8JsonWriter writer, StrictNumeric<T> value, JsonWriteHandler<T> write) where T : struct
    {
        if (value.IsSet) write(writer, value.Value!.Value);
        else if (value.IsCleared) writer.WriteStringValue("");
        else writer.WriteNullValue();
    }

    public static StrictNumeric<T> ReadStrictNumeric<T>(ref Utf8JsonReader reader, JsonLiteReadOptions options, JsonReadHandler<T> read)
        where T : struct
    {
        if (reader.TokenType == JsonTokenType.Null) return StrictNumeric<T>.Unchanged;
        if (reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(""u8)) return StrictNumeric<T>.Cleared;
        if (reader.TokenType != JsonTokenType.Number)
            throw JsonLiteRead.Fail(ref reader, "Expected a JSON number, an empty string (clear) or null (unchanged).");
        var strict = options.NumbersFromStrings
            ? new JsonLiteReadOptions { PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive }
            : options;
        return StrictNumeric<T>.Of(read(ref reader, strict));
    }

    // A configured-field map is written with its keys in ordinal order, whatever order it was built in, and each value as
    // the scalar, flat string array or object of scalars it holds. It is read with the same admission the MCP binder
    // applies, so a value the MCP half refuses is refused here too.
    public static void WriteConfiguredFieldMap(Utf8JsonWriter writer, ConfiguredFieldMap value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        var keys = new List<string>(value.Keys);
        keys.Sort(StringComparer.Ordinal);
        writer.WriteStartObject();
        foreach (var key in keys)
        {
            writer.WritePropertyName(key);
            WriteFieldValue(writer, value[key], key);
        }
        writer.WriteEndObject();
    }

    public static ConfiguredFieldMap ReadConfiguredFieldMap(ref Utf8JsonReader reader, JsonLiteReadOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null!;
        using var document = JsonDocument.ParseValue(ref reader);
        var element = WellFormed(document.RootElement);
        if (!McpArgs.TryConfiguredMapValue(element, "value", true, true, out var map, out var error))
            throw new JsonLiteException(error);
        return (ConfiguredFieldMap)map!;
    }

    public static void WriteFieldObjectValue(Utf8JsonWriter writer, FieldObjectValue value)
    {
        if (value is null) writer.WriteNullValue();
        else FieldObjectValue.Write(writer, value);
    }

    public static FieldObjectValue ReadFieldObjectValue(ref Utf8JsonReader reader, JsonLiteReadOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null!;
        using var document = JsonDocument.ParseValue(ref reader);
        if (!FieldObjectValue.TryBind(WellFormed(document.RootElement), out var value, out var why))
            throw new JsonLiteException("The object value was refused: " + why + ".");
        return value!;
    }

    // An object-typed member, as System.Text.Json treats it: read as a JsonElement (null stays null) and written by what
    // it holds at run time, limited to the values a JSON payload of this package carries.
    public static void WriteObject(Utf8JsonWriter writer, object? value) => WriteFieldValue(writer, value, null);

    public static object? ReadObject(ref Utf8JsonReader reader, JsonLiteReadOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        return WellFormed(JsonElement.ParseValue(ref reader));
    }

    // Set while JsonLiteHttp.ReadBodyAsync decodes a request body: only what a client sends is held to the enum's values.
    [ThreadStatic]
    private static bool readingRequest;

    internal static T AsRequest<T>(Func<T> read)
    {
        var before = readingRequest;
        readingRequest = true;
        try { return read(); }
        finally { readingRequest = before; }
    }

    // Every number an emitted codec reads as an enum passes here.
    public static TEnum DefinedEnum<TEnum>(TEnum value) where TEnum : struct, Enum =>
        !readingRequest || Enum.IsDefined(value)
        || EnumValues.Defines(typeof(TEnum), EnumValues.Bits(value, Type.GetTypeCode(typeof(TEnum)) == TypeCode.UInt64))
            ? value
            : throw new JsonLiteException(EnumValues.NotDefined);

    public static void WriteDouble(Utf8JsonWriter writer, double value) => writer.WriteNumberValue(value);

    public static double ReadDouble(ref Utf8JsonReader reader, JsonLiteReadOptions options) =>
        Finite(ref reader, JsonLiteRead.Double(ref reader, options));

    public static void WriteSingle(Utf8JsonWriter writer, float value) => writer.WriteNumberValue(value);

    public static float ReadSingle(ref Utf8JsonReader reader, JsonLiteReadOptions options) =>
        Finite(ref reader, JsonLiteRead.Single(ref reader, options));

    public static void WriteElement(Utf8JsonWriter writer, JsonElement value) => JsonLiteWrite.Element(writer, value);

    public static JsonElement ReadElement(ref Utf8JsonReader reader, JsonLiteReadOptions options) =>
        WellFormed(JsonLiteRead.Element(ref reader, options));

    private static T Finite<T>(ref Utf8JsonReader reader, T value) where T : INumberBase<T> =>
        T.IsFinite(value) ? value : throw JsonLiteRead.Fail(ref reader, "The number is not finite.");

    private static JsonElement WellFormed(JsonElement element) =>
        JsonText.IsWellFormed(element) ? element : throw new JsonLiteException(NotValidText);

    private const string NotValidText =
        "The value holds text that is not valid (a lone surrogate or bytes that are not UTF-8).";

    private static void WriteFieldValue(Utf8JsonWriter writer, object? value, string? key)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string text: writer.WriteStringValue(text); break;
            case bool flag: writer.WriteBooleanValue(flag); break;
            case double number: writer.WriteNumberValue(number); break;
            case float number: writer.WriteNumberValue(number); break;
            case decimal number: writer.WriteNumberValue(number); break;
            case int number: writer.WriteNumberValue(number); break;
            case long number: writer.WriteNumberValue(number); break;
            case JsonElement element: element.WriteTo(writer); break;
            case FieldObjectValue members: FieldObjectValue.Write(writer, members); break;
            case ConfiguredFieldMap map: WriteConfiguredFieldMap(writer, map); break;
            case IEnumerable<string> strings:
                writer.WriteStartArray();
                foreach (var element in strings) writer.WriteStringValue(element);
                writer.WriteEndArray();
                break;
            default:
                throw new InvalidOperationException(
                    (key is null ? "An object-typed value" : $"The configured field '{key}'") + " holds a "
                    + value.GetType().ToString()
                    + ", which is not a string, a number, a boolean, a flat array of strings, an object of scalars, a JsonElement or null.");
        }
    }
}
