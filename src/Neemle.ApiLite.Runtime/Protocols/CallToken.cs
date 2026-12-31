using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite;

// The token of one protocol call: the request's abort linked with the protocol's deadline. While it lives, the token is
// also the context's RequestAborted, so an action, a check and anything else that reads either sees the same one.
// Dispose puts the request's own token back, with which the protocol then writes its answer.
internal sealed class CallToken : IDisposable
{
    // The longest due time a timer takes; a longer timeout is no deadline.
    private static readonly TimeSpan LongestTimer = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly HttpContext context;
    private readonly CancellationToken aborted;
    private readonly CancellationTokenSource? deadline;
    private readonly CancellationTokenSource linked = new();
    private readonly CancellationTokenRegistration departure;
    private readonly CancellationTokenRegistration expiry;

    internal CallToken(HttpContext context, TimeSpan? timeout, TimeProvider time)
    {
        this.context = context;
        aborted = context.RequestAborted;
        deadline = timeout is { } bound && bound <= LongestTimer ? new CancellationTokenSource(bound, time) : null;
        // Taken now, so that neither callback below reads anything of the request.
        var logging = context.RequestServices?.GetService<ILoggerFactory>();
        departure = aborted.Register(() => Cancel(logging));
        if (deadline is not null) expiry = deadline.Token.Register(() => Cancel(logging));
        context.RequestAborted = linked.Token;
    }

    internal CancellationToken Token => linked.Token;

    internal bool DeadlinePassed => deadline?.IsCancellationRequested == true;

    internal bool CallerLeft => aborted.IsCancellationRequested;

    // Disposal of a registration waits for its callback when that is running on another thread.
    public void Dispose()
    {
        context.RequestAborted = aborted;
        departure.Dispose();
        expiry.Dispose();
        linked.Dispose();
        deadline?.Dispose();
    }

    // The one way the call's token is cancelled, by the caller leaving or by the deadline. What a cancellation callback
    // throws stays here: this may run on a timer, the deadline's or that of whoever replaced RequestAborted (a request
    // timeout does), where an exception ends the process.
    private void Cancel(ILoggerFactory? logging)
    {
        try
        {
            linked.Cancel();
        }
        catch (Exception failure)
        {
            Report(logging, failure);
        }
    }

    private static void Report(ILoggerFactory? logging, Exception failure)
    {
        try
        {
            logging?.CreateLogger(ProtocolFault.Category).LogError(failure, "A cancellation callback failed");
        }
        catch (Exception)
        {
            // The application's logging failed too (disposed at shutdown, or broken): nowhere is left to tell.
        }
    }
}
