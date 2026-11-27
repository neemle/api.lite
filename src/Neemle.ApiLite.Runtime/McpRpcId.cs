using System.Text.Json;

namespace Neemle.ApiLite;

public static class McpRpcId
{
    public static string? Read(JsonElement root, bool scalarOnly) =>
        root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("id", out var id)
            && (!scalarOnly || id.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            ? id.GetRawText()
            : null;
}
