using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpProgressToken
{
    internal const int MaxLength = McpStreamRequestId.MaxLength;

    internal static string? Read(JsonElement root) =>
        Member(Member(Member(root, "params"), "_meta"), "progressToken") is
        { ValueKind: JsonValueKind.String or JsonValueKind.Number } token
            ? Bounded(token.GetRawText())
            : null;

    private static string? Bounded(string raw) => raw.Length <= MaxLength ? raw : null;

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child)
            ? child
            : null;
}
