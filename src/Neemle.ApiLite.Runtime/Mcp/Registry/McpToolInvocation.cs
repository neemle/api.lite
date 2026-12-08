using System.Text.Json;

namespace Neemle.ApiLite;

// What a runtime tool's handler and gate are given for one call: the same facts the host's Dispatch receives.
public sealed record McpToolInvocation(
    string Name, IServiceProvider Services, McpCaller Caller, string RpcId, JsonElement Arguments);
