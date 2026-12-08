using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiJson
{
    public static bool TryMember(JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value);
    }

    public static bool TryObject(JsonElement parent, string name, out JsonElement value) =>
        TryMember(parent, name, out value) && value.ValueKind == JsonValueKind.Object;

    public static bool TryText(JsonElement parent, string name, out string text)
    {
        text = "";
        if (!TryMember(parent, name, out var value) || value.ValueKind != JsonValueKind.String) return false;
        text = value.GetString()!;
        return true;
    }

    public static bool IsReference(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object && TryText(value, "$ref", out _);
}
