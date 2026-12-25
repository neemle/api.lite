using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed class McpEventsStreamWire(
    McpSseWriter writer, HttpContext context, CancellationTokenSource cut, McpOptions options)
{
    internal CancellationToken Closed { get; } = writer.Closed;

    internal McpOptions Options => options;

    internal long SentAt { get; private set; }

    internal async Task<bool> SendAsync(ReadOnlyMemory<byte> json)
    {
        var sent = await McpBoundedWrite.RunAsync(
            () => writer.WriteMessageAsync(json), options.ProgressWriteTimeout, options.TimeProvider,
            () => CutAsync(context, cut));
        SentAt = options.TimeProvider.GetTimestamp();
        return sent;
    }

    internal static async Task CutAsync(HttpContext context, CancellationTokenSource cut)
    {
        await cut.CancelAsync();
        context.Abort();
    }
}
