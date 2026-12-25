using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Neemle.ApiLite;

internal static class ContextJsonNumbers
{
    private static readonly JsonDocumentOptions Lenient =
        new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = int.MaxValue };

    internal static void RequireFinite(byte[] utf8, JsonTypeInfo body)
    {
        using var document = JsonDocument.Parse(utf8, Lenient);
        var pending = new Stack<(JsonElement Value, JsonTypeInfo Info)>();
        pending.Push((document.RootElement, Unwrapped(body.Options, body.Type)));
        while (pending.TryPop(out var next)) Visit(next.Value, next.Info, pending);
    }

    private static JsonTypeInfo Unwrapped(JsonSerializerOptions options, Type type) =>
        options.GetTypeInfo(Nullable.GetUnderlyingType(type) ?? type);

    private static void Visit(JsonElement value, JsonTypeInfo info, Stack<(JsonElement, JsonTypeInfo)> pending)
    {
        if (info.Kind == JsonTypeInfoKind.None) Number(value, info.Type);
        else if (info.Kind == JsonTypeInfoKind.Enumerable) Items(value, info, pending);
        else if (value.ValueKind == JsonValueKind.Object) Members(value, info, pending);
    }

    private static void Items(JsonElement value, JsonTypeInfo info, Stack<(JsonElement, JsonTypeInfo)> pending)
    {
        if (value.ValueKind != JsonValueKind.Array) return;
        var item = Unwrapped(info.Options, info.ElementType!);
        foreach (var element in value.EnumerateArray()) pending.Push((element, item));
    }

    private static void Members(JsonElement value, JsonTypeInfo info, Stack<(JsonElement, JsonTypeInfo)> pending)
    {
        foreach (var member in value.EnumerateObject())
        {
            var type = info.Kind == JsonTypeInfoKind.Dictionary ? info.ElementType : Declared(info, member.Name);
            if (type is not null) pending.Push((member.Value, Unwrapped(info.Options, type)));
        }
    }

    private static Type? Declared(JsonTypeInfo info, string name)
    {
        var comparison = info.Options.PropertyNameCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var property in info.Properties)
            if (string.Equals(property.Name, name, comparison))
                return property.CustomConverter is null ? property.PropertyType : null;
        return null;
    }

    private static void Number(JsonElement value, Type target)
    {
        if (target != typeof(float) && target != typeof(double)) return;
        var text = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String => value.GetString(),
            _ => null,
        };
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var read)) return;
        if (!double.IsFinite(target == typeof(float) ? (float)read : read))
            throw new JsonException("The request body holds a number that is not finite.");
    }
}
