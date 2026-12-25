using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpStreamSlot
{
    internal static McpStreamLease? TryAcquire(McpStreamBudget budget, McpCaller caller) =>
        budget.TryAcquire(caller.UserId ?? "");

    internal static IResult Refused(HttpContext context, IResult refusal)
    {
        context.Response.Headers.RetryAfter = McpListenBody.RetryAfterSeconds;
        return refusal;
    }

    internal static async Task LeasedAsync(
        HttpContext context, McpStreamBudget budget, McpCaller caller, Func<IResult> refusal,
        Func<McpStreamLease, Task> serve)
    {
        using var lease = TryAcquire(budget, caller);
        if (lease is null)
        {
            await Refused(context, refusal()).ExecuteAsync(context);
            return;
        }

        await serve(lease);
    }
}
