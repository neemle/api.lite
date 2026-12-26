using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Neemle.ApiLite;

internal static class ContextJsonWalk
{
    private const string NotFinite = "The request body holds a number that is not finite.";

    internal static void Check(JsonElement root, JsonTypeInfo body)
    {
        var pending = new Stack<(JsonElement Value, Type? Declared)>();
        pending.Push((root, body.Type));
        while (pending.TryPop(out var next)) Visit(next.Value, next.Declared, body.Options, pending);
    }

    private static void Visit(
        JsonElement value, Type? declared, JsonSerializerOptions options, Stack<(JsonElement, Type?)> pending)
    {
        var type = Wrapped(declared is null ? null : Nullable.GetUnderlyingType(declared) ?? declared, options);
        var fraction = type == typeof(float) || type == typeof(double);
        if (type is { IsEnum: true }) RequireDefined(value, type);
        if (value.ValueKind == JsonValueKind.Number)
            Require(McpArgumentValidation.Representable(value) && Fits(value.GetDouble(), type), NotFinite);
        else if (value.ValueKind == JsonValueKind.String && fraction) RequireFiniteText(value.GetString(), type);
        else if (value.ValueKind == JsonValueKind.Array) Items(value, Info(type, options), pending);
        else if (value.ValueKind == JsonValueKind.Object) Members(value, Info(type, options), pending);
    }

    // The type an Optional<T>, a Clearable<T> or a StrictNumeric<T> holds, when the application's converter reads it as
    // the value of T. Without a converter it is read by its members and walked as the object it is.
    private static Type? Wrapped(Type? type, JsonSerializerOptions options)
    {
        if (type is not { IsGenericType: true }) return type;
        var generic = type.GetGenericTypeDefinition();
        if (generic != typeof(Optional<>) && generic != typeof(Clearable<>) && generic != typeof(StrictNumeric<>))
            return type;
        if (Info(type, options) is { Kind: JsonTypeInfoKind.Object }) return type;
        var held = type.GenericTypeArguments[0];
        return Nullable.GetUnderlyingType(held) ?? held;
    }

    // A whole number, written as a JSON number or as the text of one, is held to the values of the enum. Every other
    // token is left to the reader of the member.
    private static void RequireDefined(JsonElement value, Type type)
    {
        RequireDefinedNumber(
            value.ValueKind switch
            {
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.String => value.GetString(),
                _ => null,
            },
            type);
    }

    // A value and a dictionary key are read by one rule, signed or unsigned.
    private static void RequireDefinedNumber(string? text, Type type)
    {
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var signed))
            Require(EnumValues.Defines(type, unchecked((ulong)signed)), EnumValues.NotDefined);
        else if (ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsigned))
            Require(EnumValues.Defines(type, unsigned), EnumValues.NotDefined);
    }

    private static JsonTypeInfo? Info(Type? type, JsonSerializerOptions options) =>
        type is not null && options.TryGetTypeInfo(type, out var info) ? info : null;

    private static void Items(JsonElement value, JsonTypeInfo? info, Stack<(JsonElement, Type?)> pending)
    {
        var declared = info?.ElementType;
        foreach (var element in value.EnumerateArray()) pending.Push((element, declared));
    }

    private static void Members(JsonElement value, JsonTypeInfo? info, Stack<(JsonElement, Type?)> pending)
    {
        var sent = new HashSet<string>(
            info is { Kind: JsonTypeInfoKind.Object } && info.Options.PropertyNameCaseInsensitive
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal);
        foreach (var member in value.EnumerateObject())
        {
            Require(sent.Add(member.Name), JsonText.SentTwice);
            pending.Push((member.Value, Declared(info, member.Name)));
        }
    }

    private static Type? Declared(JsonTypeInfo? info, string name)
    {
        if (info is null) return null;
        if (info.Kind == JsonTypeInfoKind.Dictionary)
        {
            RequireDefinedKey(name, info.KeyType!);
            return info.ElementType;
        }
        var comparison = info.Options.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var property in info.Properties)
            if (string.Equals(property.Name, name, comparison))
                return property.Get is null || !ReadAsDeclared(property.CustomConverter) ? null : property.PropertyType;
        return null;
    }

    // A member with a converter of its own is read as that converter reads it. System.Text.Json's enum converters are
    // the ones whose reading is known: they take a number the enum does not define.
    private static bool ReadAsDeclared(JsonConverter? converter) =>
        converter is null || converter.GetType().Assembly == typeof(JsonSerializer).Assembly;

    private static void RequireDefinedKey(string name, Type key)
    {
        if (key.IsEnum) RequireDefinedNumber(name, key);
    }

    private static void RequireFiniteText(string? text, Type? type)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var read))
            Require(Fits(read, type), NotFinite);
    }

    private static bool Fits(double read, Type? type) =>
        double.IsFinite(type == typeof(float) ? (float)read : read);

    private static void Require(bool holds, string otherwise)
    {
        if (!holds) throw new JsonException(otherwise);
    }
}
