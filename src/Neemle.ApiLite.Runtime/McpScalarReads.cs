using System.Globalization;
using System.Text;
using System.Text.Json;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

internal static class McpScalarReads
{
    internal const string Dropped =
        " A value that cannot be READ is refused rather than dropped: "
        + "a dropped argument is indistinguishable from one that was never sent. Nothing was changed.";

    private const string UnreadableName = "\uFFFD";

    internal static bool Member(JsonElement a, string name, out JsonElement value)
    {
        value = default;
        if (a.ValueKind != JsonValueKind.Object) return false;
        try { return a.TryGetProperty(name, out value); }
        catch (InvalidOperationException) { return ReadableMember(a, name, out value); }
    }

    private static bool ReadableMember(JsonElement a, string name, out JsonElement value)
    {
        value = default;
        var found = false;
        foreach (var property in a.EnumerateObject())
        {
            if (!Names(property, name)) continue;
            value = property.Value;
            found = true;
        }
        return found;
    }

    private static bool Names(JsonProperty property, string name)
    {
        try { return property.NameEquals(name); }
        catch (InvalidOperationException) { return false; }
    }

    internal static string Name(JsonProperty property)
    {
        try { return property.Name; }
        catch (InvalidOperationException) { return UnreadableName; }
    }

    internal static string? Text(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String) return null;
        try { return value.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    internal static string? Sent(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number ? value.GetRawText() : Text(value);

    internal static int? Int(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number) return value.TryGetInt32(out var number) ? number : null;
        var text = Text(value);
        return !ApiParamChecks.IsPadded(text)
            && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : null;
    }

    internal static double? Double(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return McpArgumentValidation.Representable(value) ? value.GetDouble() : null;
        var text = Text(value);
        return !ApiParamChecks.IsPadded(text)
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed) ? parsed : null;
    }

    // Every MCP read of a UUID: a padded text is none.
    internal static bool TryUuid(string? text, out Guid value)
    {
        value = Guid.Empty;
        return !ApiParamChecks.IsPadded(text) && Guid.TryParse(text, out value);
    }

    internal static JsonLiteValue? Any(JsonElement value)
    {
        if (!JsonText.IsWellFormed(value) || Fault(value) is not null) return null;
        try { return JsonLiteValue.Parse(value.GetRawText()); }
        catch (JsonException) { return null; }
    }

    internal static string? Unsent(JsonElement a, string name)
    {
        if (!Member(a, name, out var value)) return name + " is required";
        return value.ValueKind == JsonValueKind.Null ? name + " must not be null" : null;
    }

    private static string? Fault(JsonElement value) => JsonText.Fault(Encoding.UTF8.GetBytes(value.GetRawText()));

    internal static bool TryReadable(JsonElement a, string name, string form, out string error)
    {
        var expected = Expected(form);
        error = "";
        if (!Member(a, name, out var value) || value.ValueKind == JsonValueKind.Null) return true;
        if (Readable(value, form)) return true;
        error = form == "json" && JsonText.IsWellFormed(value) && Fault(value) == JsonText.SentTwice
            ? McpArgs.RepeatedMember($"A member of '{name}'")
            : $"{name} must be {expected}; got {Got(value, form is "integer" or "number")}." + Dropped;
        return false;
    }

    private static string Expected(string form) => form switch
    {
        "uuid" => "a UUID",
        "integer" => "a whole number",
        "number" => "a finite number",
        "boolean" => "a boolean, unquoted true or false",
        "string" => "a string",
        "json" => "a JSON value nested at most 64 levels",
        _ => throw new ArgumentOutOfRangeException(
            nameof(form), form, "uuid, integer, number, boolean, string or json"),
    };

    private static bool Readable(JsonElement value, string form)
    {
        if (form == "string") return Text(value) is not null;
        if (Text(value) is { Length: 0 }) return true;
        return form switch
        {
            "uuid" => TryUuid(Text(value), out _),
            "integer" => Int(value) is not null,
            "number" => Double(value) is not null,
            "json" => Any(value) is not null,
            _ => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        };
    }

    private static string Got(JsonElement value, bool numeric)
    {
        if (value.ValueKind == JsonValueKind.String)
            return Text(value) is { } text ? $"\"{McpArgs.Echo(text)}\"" : "a string that is not valid text";
        if (value.ValueKind == JsonValueKind.Number && numeric)
            return McpArgs.Echo(value.GetRawText());
        var kind = McpArgs.WireKind(value.ValueKind);
        return $"{McpArgumentValidation.Article(kind)} {kind}";
    }

    internal static bool TryGuidSet(
        JsonElement a, string name, bool skip, out List<Guid>? value, out string error)
    {
        value = null;
        error = "";
        if (!Member(a, name, out var set) || set.ValueKind == JsonValueKind.Null) return true;
        if (set.ValueKind != JsonValueKind.Array)
        {
            error = NotAGuidSet(name, set.ValueKind);
            return false;
        }
        var list = new List<Guid>();
        foreach (var item in set.EnumerateArray())
        {
            if (TryUuid(Text(item), out var parsed)) list.Add(parsed);
            else if (!skip)
            {
                error = $"{name}[{list.Count}] must be a UUID; got {Got(item, false)}. Every element of "
                    + $"{name} is a UUID string, and none is skipped." + Dropped;
                return false;
            }
        }
        value = list;
        return true;
    }

    private static string NotAGuidSet(string name, JsonValueKind kind) =>
        $"{name} must be an array of UUIDs; got a {McpArgs.WireKind(kind)}. "
        + "A single value is not accepted in its place: the argument names a SET, and a bare value "
        + "would have to be guessed into one. Nothing was written.";
}
