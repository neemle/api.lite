using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal static class EventSources
{
    internal static byte[] Key => [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    internal static JsonDocumentOptions Lenient => new()
    {
        CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    internal static JsonElement Json(string text, int depth = 64)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = depth });
        return document.RootElement.Clone();
    }

    internal static InMemoryMcpEventSource Source(Action<McpOptions>? configure, McpRandomSource random)
    {
        var options = new McpOptions { EventCursorKey = Key, TimeProvider = new ManualTimeProvider() };
        configure?.Invoke(options);
        return new InMemoryMcpEventSource(options, random);
    }
}
