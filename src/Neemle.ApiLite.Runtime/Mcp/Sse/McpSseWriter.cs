using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite;

internal sealed class McpSseWriter
{
    internal const string ContentType = "text/event-stream";

    private const string CacheControl = "no-cache";

    private const string ProxyBufferingHeader = "X-Accel-Buffering";

    private const string ProxyBuffering = "no";

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly HttpResponse response;

    private readonly TimeSpan interval;

    private readonly CancellationTokenSource closing;

    private readonly ITimer keepAlive;

    private readonly McpOptions options;

    private readonly Func<Task>? stalled;

    internal McpSseWriter(
        HttpResponse response, McpOptions options, CancellationToken aborted, Func<Task>? stalled = null)
    {
        this.response = response;
        this.options = options;
        this.stalled = stalled;
        interval = options.KeepAlive;
        closing = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        Closed = closing.Token;
        keepAlive = options.TimeProvider.CreateTimer(
            _ => _ = KeepAliveAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    internal CancellationToken Closed { get; }

    internal Task<bool> OpenAsync()
    {
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = ContentType;
        response.Headers.CacheControl = CacheControl;
        response.Headers[ProxyBufferingHeader] = ProxyBuffering;
        response.HttpContext.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();
        return SendAsync(ReadOnlyMemory<byte>.Empty);
    }

    internal Task<bool> WriteMessageAsync(ReadOnlyMemory<byte> json) => SendAsync(McpSseFrame.Message(json.Span));

    internal async Task CloseAsync()
    {
        await keepAlive.DisposeAsync();
        await gate.WaitAsync();
        try
        {
            if (!Closed.IsCancellationRequested) await closing.CancelAsync();
            closing.Dispose();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<bool> SendAsync(ReadOnlyMemory<byte> frame)
    {
        await gate.WaitAsync();
        try
        {
            var sent = await TransmitAsync(frame);
            keepAlive.Change(interval, interval);
            return sent;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task KeepAliveAsync()
    {
        if (!await gate.WaitAsync(TimeSpan.Zero)) return;
        try
        {
            await PingAsync();
        }
        catch (Exception)
        {
            await closing.CancelAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    // A stream that says what to do with a stalled write bounds its keep-alive as it bounds its messages. The gate is
    // held until both the cut and the write have ended, so the stream is not closed under either.
    private async Task PingAsync()
    {
        var write = Task.FromResult(false);
        Task<bool> Transmit() => write = TransmitAsync(McpSseFrame.KeepAlive);
        if (stalled is null) await Transmit();
        else await McpBoundedWrite.RunAsync(Transmit, options.ProgressWriteTimeout, options.TimeProvider, stalled);
        await write;
    }

    private async Task<bool> TransmitAsync(ReadOnlyMemory<byte> frame)
    {
        if (Closed.IsCancellationRequested) return false;
        try
        {
            if (!frame.IsEmpty) await response.Body.WriteAsync(frame, Closed);
            await response.Body.FlushAsync(Closed);
            return true;
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException)
        {
            await closing.CancelAsync();
            return false;
        }
    }
}
