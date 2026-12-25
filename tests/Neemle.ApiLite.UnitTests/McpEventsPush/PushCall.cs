using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class PushCall(
    DefaultHttpContext context, McpListenSink sink, McpListenLifetime lifetime, Task run)
{
    private const string Head = "event: message\ndata: ";

    internal DefaultHttpContext Context => context;

    internal McpListenSink Sink => sink;

    internal McpListenLifetime Lifetime => lifetime;

    internal Task Run => run;

    internal PushResponse Response { get; init; } = null!;

    internal Task Removed { get; set; } = Task.CompletedTask;

    internal async Task<string> NextAsync()
    {
        var frame = await sink.NextAsync();
        Assert.StartsWith(Head, frame, StringComparison.Ordinal);
        Assert.EndsWith("\n\n", frame, StringComparison.Ordinal);
        return frame[Head.Length..^2];
    }

    internal async Task<JsonElement> ParamsAsync(string kind)
    {
        using var document = JsonDocument.Parse(await NextAsync());
        Assert.Equal("notifications/events/" + kind, document.RootElement.GetProperty("method").GetString());
        return document.RootElement.GetProperty("params").Clone();
    }

    internal async Task<string> EventIdAsync() => (await ParamsAsync("event")).GetProperty("eventId").GetString()!;

    internal Task EndedAsync() => run.WaitAsync(McpListenRig.Detector);

    internal async Task<string> RefusedAsync()
    {
        await EndedAsync();
        return await sink.NextAsync();
    }

    internal async Task CloseAsync()
    {
        lifetime.Disconnect();
        await EndedAsync();
        await Removed.WaitAsync(McpListenRig.Detector);
    }
}
