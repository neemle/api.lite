using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpRequestParams
{
    internal static bool Allows(JsonElement parent, string name, out JsonElement value, params JsonValueKind[] kinds)
    {
        value = default;
        if (parent.ValueKind != JsonValueKind.Object) return true;
        return McpJsonRpc.Twice(parent, name) is null
            && (!parent.TryGetProperty(name, out value)
                || value.ValueKind == JsonValueKind.Null || kinds.Contains(value.ValueKind));
    }

    // The member of an object, null where the parent is absent or no object, or holds no such member.
    internal static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;

    internal static IResult Invalid(string id, string expected) => McpEraResult.Json(
        StatusCodes.Status400BadRequest, McpWire.RpcError(id, -32602, "Invalid params: " + expected));
}
