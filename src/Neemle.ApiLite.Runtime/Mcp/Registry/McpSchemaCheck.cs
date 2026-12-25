using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpSchemaCheck
{
    internal static string? Flaw(string text, McpSchemaKind kind)
    {
        var fragment = kind == McpSchemaKind.ToolArgument;
        var large = $"over {McpRegistryLimits.MaxSchemaBytes} bytes";
        if (text.Length > McpRegistryLimits.MaxSchemaBytes) return large;
        if (McpWellFormedText.Utf8(fragment ? "{" + text + "}" : text) is not { } bytes)
            return kind == McpSchemaKind.EventType ? "that is not well-formed text" : "that is not valid JSON text";
        return bytes.Length - (fragment ? 2 : 0) > McpRegistryLimits.MaxSchemaBytes ? large : Shape(bytes, kind);
    }

    private static string? Shape(byte[] bytes, McpSchemaKind kind)
    {
        var levels = kind == McpSchemaKind.ToolArgument
            ? McpRegistryLimits.ArgumentSchemaMaxDepth
            : McpRegistryLimits.ListedSchemaMaxDepth;
        var objectOnly = kind == McpSchemaKind.EventType;
        using var document = Parsed(bytes);
        if (document is null || (objectOnly && document.RootElement.ValueKind != JsonValueKind.Object))
            return objectOnly ? "that is not a JSON object" : "that is not valid JSON";
        return McpEventArguments.FitsDepth(document.RootElement, levels) ? null : $"nested over {levels} levels";
    }

    private static JsonDocument? Parsed(byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
