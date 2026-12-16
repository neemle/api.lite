using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpProgressSink : IMcpProgress, IAsyncDisposable
{
    internal const string ItemKey = "Neemle.ApiLite.Mcp.Progress";

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly HttpContext context;

    private readonly CancellationToken aborted;

    private readonly CancellationTokenSource ending;

    private readonly McpSseWriter writer;

    private readonly string token;

    private readonly TimeProvider time;

    private readonly TimeSpan interval;

    private readonly TimeSpan limit;

    private volatile bool done;

    private volatile bool stalled;

    private bool opened;

    private double? sentProgress;

    private long sentAt;

    private McpProgressSink(HttpContext context, string token, McpOptions options)
    {
        this.context = context;
        this.token = token;
        time = options.TimeProvider;
        interval = options.ProgressMinInterval;
        limit = options.ProgressWriteTimeout;
        aborted = context.RequestAborted;
        ending = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        writer = new McpSseWriter(context.Response, options, ending.Token);
    }

    internal static McpProgressSink Begin(HttpContext context, string token, McpOptions options)
    {
        var sink = new McpProgressSink(context, token, options);
        context.RequestAborted = sink.writer.Closed;
        context.Items[ItemKey] = (Func<IMcpProgress>)(() => sink);
        return sink;
    }

    internal static IMcpProgress For(IServiceProvider services) =>
        services.GetService<IHttpContextAccessor>() is { HttpContext: { } http }
        && http.Items.TryGetValue(ItemKey, out var held) && held is Func<IMcpProgress> sink
            ? sink()
            : McpProgressNone.Instance;

    public async Task ReportAsync(double progress, double? total = null, string? message = null)
    {
        if (!double.IsFinite(progress) || !await gate.WaitAsync(TimeSpan.Zero)) return;
        try
        {
            if (Admits(progress)) await SendAsync(progress, total, message);
        }
        catch (Exception)
        {
            done = true;
        }
        finally
        {
            gate.Release();
        }
    }

    internal async Task<IResult> CompleteAsync(string answer)
    {
        await gate.WaitAsync();
        try
        {
            done = true;
            return opened ? await StreamResultAsync(answer) : McpModernToolsCall.Result(answer);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        done = true;
        context.RequestAborted = aborted;
        context.Items.Remove(ItemKey);
        await writer.CloseAsync();
        ending.Dispose();
    }

    private bool Admits(double progress) =>
        !done && (sentProgress is not { } last || progress > last)
        && (sentProgress is null || time.GetElapsedTime(sentAt) >= interval);

    private async Task SendAsync(double progress, double? total, string? message)
    {
        if (!opened)
        {
            opened = true;
            if (!await BoundedAsync(writer.OpenAsync)) return;
        }

        var frame = McpProgressFrame.Notification(token, progress, total, message);
        if (!await BoundedAsync(() => writer.WriteMessageAsync(frame))) return;
        (sentProgress, sentAt) = (progress, time.GetTimestamp());
    }

    private async Task<IResult> StreamResultAsync(string answer)
    {
        try
        {
            var frame = Encoding.UTF8.GetBytes(McpModernToolsCall.WithResultType(answer));
            if (stalled || !await BoundedAsync(() => writer.WriteMessageAsync(frame))) context.Abort();
        }
        catch (Exception)
        {
            context.Abort();
        }

        return Results.Empty;
    }

    private async Task<bool> BoundedAsync(Func<Task<bool>> start)
    {
        using var watch = new CancellationTokenSource();
        var expired = Task.Delay(limit, time, watch.Token);
        var write = start();
        if (await Task.WhenAny(write, expired) == write)
        {
            await watch.CancelAsync();
            return await write;
        }

        await CutAsync();
        return false;
    }

    private async Task CutAsync()
    {
        stalled = true;
        done = true;
        try
        {
            await ending.CancelAsync();
        }
        catch (Exception)
        {
        }
    }
}
