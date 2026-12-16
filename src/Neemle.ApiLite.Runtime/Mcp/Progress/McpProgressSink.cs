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

    private readonly McpSseWriter writer;

    private readonly string token;

    private readonly TimeProvider time;

    private readonly TimeSpan interval;

    private volatile bool done;

    private bool opened;

    private double? sentProgress;

    private long sentAt;

    private McpProgressSink(HttpContext context, string token, McpOptions options)
    {
        this.context = context;
        this.token = token;
        time = options.TimeProvider;
        interval = options.ProgressMinInterval;
        aborted = context.RequestAborted;
        writer = new McpSseWriter(context.Response, options, aborted);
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
    }

    private bool Admits(double progress) =>
        !done && (sentProgress is not { } last || progress > last)
        && (sentProgress is null || time.GetElapsedTime(sentAt) >= interval);

    private async Task SendAsync(double progress, double? total, string? message)
    {
        if (!opened)
        {
            opened = true;
            if (!await writer.OpenAsync()) return;
        }

        if (!await writer.WriteMessageAsync(McpProgressFrame.Notification(token, progress, total, message))) return;
        (sentProgress, sentAt) = (progress, time.GetTimestamp());
    }

    private async Task<IResult> StreamResultAsync(string answer)
    {
        try
        {
            await writer.WriteMessageAsync(Encoding.UTF8.GetBytes(McpModernToolsCall.WithResultType(answer)));
        }
        catch (Exception)
        {
            context.Abort();
        }

        return Results.Empty;
    }
}
