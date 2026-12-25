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
        using var watch = new CancellationTokenSource();
        var expired = Task.Delay(options.ProgressWriteTimeout, options.TimeProvider, watch.Token);
        var write = writer.WriteMessageAsync(json);
        if (await Task.WhenAny(write, expired) != write)
        {
            await cut.CancelAsync();
            context.Abort();
            return false;
        }

        await watch.CancelAsync();
        SentAt = options.TimeProvider.GetTimestamp();
        return await write;
    }
}
