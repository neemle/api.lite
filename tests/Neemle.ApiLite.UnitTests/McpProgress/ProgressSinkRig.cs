using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite.Tests;

internal sealed class ProgressSinkRig
{
    internal ProgressSinkRig(
        Stream? body = null, TimeSpan? interval = null, CancellationToken aborted = default, TimeSpan? limit = null)
    {
        Options = new McpOptions
        {
            TimeProvider = Time,
            ProgressMinInterval = interval ?? TimeSpan.Zero,
            ProgressWriteTimeout = limit ?? Limit,
        };
        Body = new RecordingResponseBody();
        Context = new DefaultHttpContext();
        Context.Features.Set<IHttpRequestLifetimeFeature>(Lifetime);
        Context.RequestAborted = aborted;
        Context.Response.Body = body ?? Body;
        Sink = McpProgressSink.Begin(Context, "\"tok\"", Options);
    }

    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    internal ManualTimeProvider Time { get; } = new();

    internal McpListenLifetime Lifetime { get; } = new();

    internal McpOptions Options { get; }

    internal RecordingResponseBody Body { get; }

    internal DefaultHttpContext Context { get; }

    internal McpProgressSink Sink { get; }

    internal IReadOnlyList<string> Frames => Text(Body);

    internal static IReadOnlyList<string> Text(RecordingResponseBody body) =>
        [.. body.Chunks.Select(chunk => Encoding.UTF8.GetString(chunk))];

    internal static string Answer => McpWire.ToolText("5", "done");

    internal static string Final => "event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":5,\"result\":{"
        + "\"resultType\":\"complete\",\"content\":[{\"type\":\"text\",\"text\":\"done\"}]}}\n\n";

    internal static string Notification(string progress, string? message = null) =>
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":"
        + "{\"progressToken\":\"tok\",\"progress\":" + progress
        + (message is null ? "" : ",\"message\":\"" + message + "\"") + "}}\n\n";
}
