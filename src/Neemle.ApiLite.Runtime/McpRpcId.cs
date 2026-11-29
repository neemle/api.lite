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

    // The JSON-RPC id of a request body the application holds as bytes, for an answer written before the request
    // reaches the MCP host (a refusal at admission, for instance): the id's raw JSON text, as Read returns it, or null
    // when the body is not one well-formed JSON document or carries no such id.
    public static string? Recover(ReadOnlyMemory<byte> body, bool scalarOnly)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return Read(document.RootElement, scalarOnly);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
