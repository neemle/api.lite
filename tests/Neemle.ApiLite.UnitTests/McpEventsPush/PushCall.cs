using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class PushCall(McpListenCall call)
{
    private const string Head = "event: message\ndata: ";

    internal DefaultHttpContext Context => call.Context;

    internal McpListenSink Sink => call.Sink;

    internal McpListenLifetime Lifetime => call.Lifetime;

    internal Task Run => call.Run;

    internal Task Removed { get; set; } = Task.CompletedTask;

    internal async Task<string> NextAsync()
    {
        var frame = await Sink.NextAsync();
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

    internal async Task CompletedAsync(string id = "1") =>
        Assert.Equal(McpListenRig.Completed(id), await Sink.NextAsync());

    internal async Task TerminatedAsync(string terminated)
    {
        Assert.Equal(terminated, await NextAsync());
        await CompletedAsync();
        await EndedAsync();
        await Removed.WaitAsync(McpListenRig.Detector);
    }

    internal Task EndedAsync() => call.EndedAsync();

    internal async Task<string> RefusedAsync()
    {
        await EndedAsync();
        return await Sink.NextAsync();
    }

    internal async Task CloseAsync()
    {
        await call.CloseAsync();
        await Removed.WaitAsync(McpListenRig.Detector);
    }
}
