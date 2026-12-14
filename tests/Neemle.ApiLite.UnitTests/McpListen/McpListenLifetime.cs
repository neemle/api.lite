using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenLifetime : IHttpRequestLifetimeFeature
{
    private readonly CancellationTokenSource client = new();

    internal McpListenLifetime() => RequestAborted = client.Token;

    public CancellationToken RequestAborted { get; set; }

    internal bool Aborted { get; private set; }

    public void Abort()
    {
        Aborted = true;
        client.Cancel();
    }

    internal void Disconnect() => client.Cancel();
}
