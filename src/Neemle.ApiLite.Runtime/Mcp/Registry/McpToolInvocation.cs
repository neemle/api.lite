using System.Text.Json;

namespace Neemle.ApiLite;

// What a runtime tool's handler and gate are given for one call: the same facts the host's Dispatch receives. The
// token is cancelled when the request carrying the call is aborted; it is never cancelled for a call made outside a
// request.
public sealed record McpToolInvocation(
    string Name, IServiceProvider Services, McpCaller Caller, string RpcId, JsonElement Arguments,
    CancellationToken CancellationToken = default)
{
    public IMcpProgress Progress { get; init; } = McpProgressNone.Instance;
}
