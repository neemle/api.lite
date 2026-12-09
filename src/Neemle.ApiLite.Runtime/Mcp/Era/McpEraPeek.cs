using System.Text.Json;

namespace Neemle.ApiLite;

internal readonly record struct McpEraPeek(string Id, string? MetaVersion)
{
    internal static McpEraPeek Absent { get; } = new("null", null);

    internal static async Task<McpEraPeek> ReadAsync(McpRequestBody body)
    {
        try
        {
            var bytes = await body.ReadAsync();
            if (bytes is null) return Absent;
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            var meta = Member(Member(Member(root, "params"), "_meta"), McpJsonRpc.ProtocolVersionMetaKey);
            return new McpEraPeek(
                McpRpcId.Read(root, scalarOnly: true) ?? "null",
                meta is { ValueKind: JsonValueKind.String } version ? version.GetString() : null);
        }
        catch (Exception)
        {
            return Absent;
        }
    }

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child) ? child : null;
}
