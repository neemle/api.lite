using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenCall(
    DefaultHttpContext context, McpListenSink sink, McpListenLifetime lifetime, Task run)
{
    internal DefaultHttpContext Context => context;

    internal McpListenSink Sink => sink;

    internal McpListenLifetime Lifetime => lifetime;

    internal Task Run => run;

    internal McpListenSubscription Subscription { get; set; } = null!;

    internal Task EndedAsync() => run.WaitAsync(McpListenRig.Detector);

    internal Task CloseAsync()
    {
        lifetime.Disconnect();
        return EndedAsync();
    }
}
