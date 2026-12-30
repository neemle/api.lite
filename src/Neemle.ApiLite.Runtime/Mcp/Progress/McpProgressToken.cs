using System.Text.Json;
using static Neemle.ApiLite.McpRequestParams;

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
}
