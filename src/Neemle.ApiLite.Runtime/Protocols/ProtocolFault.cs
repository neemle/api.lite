using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Neemle.ApiLite;

// The catch around an operation call. An unexpected exception is logged and answered with a constant text, so that no
// exception message and no stack trace reaches a caller. A cancellation after the call's token fired (the caller left,
// or the deadline passed) is expected and is not logged; the protocol answers it from the token.
internal static class ProtocolFault
{
    internal const string Text = "Internal error";

    internal const string Category = "Neemle.ApiLite.Protocols";

    internal static async Task<CallResult> GuardAsync(HttpContext context, Func<Task<CallResult>> call)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return Answer();
        }
        catch (Exception failure)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category)
                .LogError(failure, "A protocol call failed");
            return Answer();
        }
    }

    private static CallResult Answer() => new(CallStatus.Internal) { Text = Text };
}
