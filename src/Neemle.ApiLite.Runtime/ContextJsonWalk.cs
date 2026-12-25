using System.Globalization;
using System.Text.Json;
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
        var type = declared is null ? null : Nullable.GetUnderlyingType(declared) ?? declared;
        var fraction = type == typeof(float) || type == typeof(double);
        if (value.ValueKind == JsonValueKind.Number)
            Require(McpArgumentValidation.Representable(value) && Fits(value.GetDouble(), type), NotFinite);
        else if (value.ValueKind == JsonValueKind.String && fraction) RequireFiniteText(value.GetString(), type);
        else if (value.ValueKind == JsonValueKind.Array) Items(value, Info(type, options), pending);
        else if (value.ValueKind == JsonValueKind.Object) Members(value, Info(type, options), pending);
    }

    private static JsonTypeInfo? Info(Type? type, JsonSerializerOptions options) =>
        type is null ? null : options.GetTypeInfo(type);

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
        if (info.Kind == JsonTypeInfoKind.Dictionary) return info.ElementType;
        var comparison = info.Options.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var property in info.Properties)
            if (string.Equals(property.Name, name, comparison))
                return property.Get is null || property.CustomConverter is not null ? null : property.PropertyType;
        return null;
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
