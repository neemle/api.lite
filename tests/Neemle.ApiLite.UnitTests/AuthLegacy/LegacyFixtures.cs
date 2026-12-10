using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// A host's own synchronous IAuthenticator that counts what it was asked and answers a fixed user.
internal sealed class CountingAuthenticator(string? user) : IAuthenticator
{
    private int count;

    internal int Count => Volatile.Read(ref count);

    public string? Authenticate(HttpContext ctx)
    {
        Interlocked.Increment(ref count);
        return user;
    }
}

// A host authenticator that throws, counting each ask.
internal sealed class ThrowingAuthenticator : IAuthenticator
{
    private int count;

    internal int Count => Volatile.Read(ref count);

    public string? Authenticate(HttpContext ctx)
    {
        Interlocked.Increment(ref count);
        throw new InvalidOperationException("the host authenticator failed");
    }
}

// A host authenticator that admits exactly one bearer token.
internal sealed class TokenAuthenticator(string token, string user) : IAuthenticator
{
    public string? Authenticate(HttpContext ctx) => ctx.Request.Headers.Authorization == "Bearer " + token ? user : null;
}

// A provider that admits exactly one bearer token, is anonymous without a credential and fails any other.
internal sealed class TokenProvider(string name, string token, string user) : IAuthenticationProvider
{
    public string Name { get; } = name;

    public AuthSchemeDescriptor Descriptor { get; } = new("token", OpenApiSecuritySchemeObject.Http("bearer"));

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (header.Length == 0) return Task.FromResult(AuthResult.Anonymous());
        return Task.FromResult(header == "Bearer " + token
            ? AuthResult.Authenticated(new AuthPrincipal(user, "token", CredentialKind.Bearer))
            : AuthResult.Failed());
    }
}

// An MCP host with one tool that records the caller it was given.
internal sealed class CaptureMcpHost : McpHost
{
    internal McpCaller? Caller { get; private set; }

    internal int Calls { get; private set; }

    protected override IReadOnlyList<McpToolSpec> Catalogue => [new McpToolSpec("cap.tool", "captures the caller", [])];

    protected override Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, System.Text.Json.JsonElement arguments)
    {
        Caller = caller;
        Calls++;
        return Task.FromResult(McpWire.RpcError(id, -32000, "captured"));
    }
}

internal static class LegacyHost
{
    internal const string ToolCall = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"cap.tool\",\"arguments\":{}}}";

    internal const string UnauthorizedGolden = "{\"error\":\"Unauthorized\"}";

    // The merge base's own wiring for a host with an IAuthenticator: no Auth configuration unless a test gives one.
    internal static ChainHost Start(
        IAuthenticator? host, bool hostFirst = false, Action<ApiLiteOptions>? options = null, bool rest = true,
        CaptureMcpHost? capture = null, bool mcp = true) =>
        ChainHost.Start(
            options ?? (_ => { }), host: host, hostFirst: hostFirst, rest: rest, mcp: mcp,
            mcpHost: capture is null
                ? null
                : new ApiLiteMcpHostRegistration(
                    "ChainAsm", "ChainHost", _ => capture, [new ApiLiteRequirement(typeof(IAuthenticator), "Cap.Tool")]));

    internal static Task<ChainReply> CallTool(ChainHost host, string? token = null) =>
        host.Send("/mcp", "POST", "application/json", ToolCall, token is null ? null : Bearer(token));

    internal static Task<ChainReply> GetProtected(ChainHost host, string? token = null) =>
        host.Send(ChainHost.ProtectedPath, prepare: token is null ? null : Bearer(token));

    private static Action<HttpContext> Bearer(string token) => c => c.Request.Headers.Authorization = "Bearer " + token;
}
