using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpStreamSlot
{
    internal static async Task LeasedAsync(
        HttpContext context, McpStreamBudget budget, McpCaller caller, Func<IResult> refusal,
        Func<McpStreamLease, Task> serve)
    {
        using var lease = budget.TryAcquire(caller.UserId ?? "");
        if (lease is null)
        {
            context.Response.Headers.RetryAfter = McpListenBody.RetryAfterSeconds;
            await refusal().ExecuteAsync(context);
            return;
        }

        await serve(lease);
    }
}
