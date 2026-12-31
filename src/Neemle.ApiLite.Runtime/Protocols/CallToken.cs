using Microsoft.AspNetCore.Http;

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

    internal CallToken(HttpContext context, TimeSpan? timeout, TimeProvider time)
    {
        this.context = context;
        aborted = context.RequestAborted;
        deadline = timeout is { } bound && bound <= LongestTimer ? new CancellationTokenSource(bound, time) : null;
        linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, deadline?.Token ?? CancellationToken.None);
        context.RequestAborted = linked.Token;
    }

    internal CancellationToken Token => linked.Token;

    internal bool DeadlinePassed => deadline?.IsCancellationRequested == true;

    internal bool CallerLeft => aborted.IsCancellationRequested;

    public void Dispose()
    {
        context.RequestAborted = aborted;
        linked.Dispose();
        deadline?.Dispose();
    }
}
