using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class EventSourceRig
{
    internal const string Refusal =
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32602,\"message\":\"Invalid params: cursor\"}}";

    internal static byte[] Key => [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    internal static JsonElement Json(string text, int depth = 64)
    {
        using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = depth });
        return document.RootElement.Clone();
    }

    internal static InMemoryMcpEventSource Source(
        Action<McpOptions>? configure = null, McpRandomSource? random = null)
    {
        var options = new McpOptions { EventCursorKey = Key, TimeProvider = new ManualTimeProvider() };
        configure?.Invoke(options);
        return new InMemoryMcpEventSource(options, random ?? new EventSourceRandom(1000));
    }

    internal static async Task<McpEventOccurrence> Publish(
        IMcpEventSource source, string name = "orders", string? arguments = null, string data = "{}",
        string? id = null) =>
        await source.PublishAsync(new McpEventPublication(name, Json(data))
        {
            Arguments = arguments is null ? null : Json(arguments),
            EventId = id,
        });

    internal static async Task<McpEventBatch> Read(
        IMcpEventSource source, string? cursor, string name = "orders", string? arguments = null) =>
        await source.ReadAsync(new McpEventRead(name)
        {
            Arguments = arguments is null ? null : Json(arguments),
            Cursor = cursor,
        });

    internal static async Task<string> From(IMcpEventSource source, string name = "orders") =>
        (await Read(source, null, name)).Cursor;

    internal static async Task<string> RefusedCursor(IMcpEventSource source, string cursor, string name = "orders")
    {
        var refused = await Assert.ThrowsAsync<McpEventRefusedException>(() => Read(source, cursor, name));
        Assert.Equal("cursor", refused.Member);
        return McpWire.RpcError("1", -32602, refused.Message);
    }

    internal static string[] Ids(McpEventBatch batch) => [.. batch.Events.Select(e => e.EventId)];
}
