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
    private readonly CancellationTokenSource linked;
    private readonly CancellationTokenRegistration expiry;

    internal CallToken(HttpContext context, TimeSpan? timeout, TimeProvider time)
    {
        this.context = context;
        aborted = context.RequestAborted;
        deadline = timeout is { } bound && bound <= LongestTimer ? new CancellationTokenSource(bound, time) : null;
        linked = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        // Taken now, so that the timer's thread reads nothing of the request.
        var logging = context.RequestServices?.GetService<ILoggerFactory>();
        if (deadline is not null) expiry = deadline.Token.Register(() => Expire(logging));
        context.RequestAborted = linked.Token;
    }

    internal CancellationToken Token => linked.Token;

    internal bool DeadlinePassed => deadline?.IsCancellationRequested == true;

    internal bool CallerLeft => aborted.IsCancellationRequested;

    // Disposal of the registration waits for a deadline that is firing on another thread.
    public void Dispose()
    {
        context.RequestAborted = aborted;
        expiry.Dispose();
        linked.Dispose();
        deadline?.Dispose();
    }

    // The deadline passed. What a cancellation callback throws must not leave this method: it runs on the timer, where
    // an exception ends the process. (On an abort the callbacks run inside the server, which catches.)
    private void Expire(ILoggerFactory? logging)
    {
        try
        {
            linked.Cancel();
        }
        catch (Exception failure)
        {
            logging?.CreateLogger(ProtocolFault.Category).LogError(failure, "A cancellation callback failed");
        }
    }
}
