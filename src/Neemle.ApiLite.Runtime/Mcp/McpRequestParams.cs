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

    internal static IResult Invalid(string id, string expected) => McpEraResult.Json(
        StatusCodes.Status400BadRequest, McpWire.RpcError(id, -32602, "Invalid params: " + expected));
}
