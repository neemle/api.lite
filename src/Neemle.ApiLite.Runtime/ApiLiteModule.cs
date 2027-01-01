using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

public sealed record ApiLiteRequirement(Type Service, string NeededBy)
{
    public AuthSurface? OrProviderOn { get; init; }

    // Set on the requirement of one action that restricts its caller with [Authorize(Scheme = ...)]: the list as
    // written, which start-up checks against the providers. Such a requirement adds no service and no protected site.
    public string? Schemes { get; init; }
}

public sealed class ApiLiteModule(
    string assembly,
    Action<IEndpointRouteBuilder> mapEndpoints,
    string openApiPaths,
    string openApiSchemas,
    params ApiLiteRequirement[] requires)
{
    public string Assembly { get; } = assembly;

    public Action<IEndpointRouteBuilder> MapEndpoints { get; } = mapEndpoints;

    public string OpenApiPaths { get; } = openApiPaths;

    public string OpenApiSchemas { get; } = openApiSchemas;

    public IReadOnlyList<ApiLiteRequirement> Requires { get; } = requires;
}

// Requires: the services the MCP tools of the host need that no default supplies (the authenticator and the authorizer
// of an [Authorize] or [RequirePermission] tool), checked at start-up like the requirements of a module.
public sealed record ApiLiteMcpHostRegistration(
    string Assembly, string Host, Func<IServiceProvider, McpHost> Create,
    IReadOnlyList<ApiLiteRequirement>? Requires = null)
{
    // The registration of the previous release: a host compiled against it declares no requirement. The default of
    // Requires keeps a caller that names the three arguments (Assembly:, Host:, Create:) compiling; this constructor
    // keeps the three-argument signature a host compiled against that release calls.
    public ApiLiteMcpHostRegistration(string assembly, string host, Func<IServiceProvider, McpHost> create)
        : this(assembly, host, create, null)
    {
    }
}

public static class ApiLiteRegistry
{
    private static readonly Lock Gate = new();
    private static readonly List<ApiLiteModule> modules = [];
    private static readonly List<ApiLiteMcpHostRegistration> mcpHosts = [];
    private static readonly List<ApiLiteProtocolModule> protocolModules = [];

    // One per assembly and surface: each protocol registers from its own generated file.
    public static void RegisterProtocol(ApiLiteProtocolModule module)
    {
        lock (Gate)
        {
            protocolModules.RemoveAll(p => p.Assembly == module.Assembly && p.Surface == module.Surface);
            protocolModules.Add(module);
        }
    }

    public static IReadOnlyList<ApiLiteProtocolModule> ProtocolModules
    {
        get { lock (Gate) return [.. protocolModules]; }
    }

    public static void Register(ApiLiteModule module)
    {
        lock (Gate)
        {
            modules.RemoveAll(m => m.Assembly == module.Assembly);
            modules.Add(module);
        }
    }

    public static void RegisterMcpHost(ApiLiteMcpHostRegistration host)
    {
        lock (Gate)
        {
            mcpHosts.RemoveAll(h => h.Assembly == host.Assembly);
            mcpHosts.Add(host);
        }
    }

    public static IReadOnlyList<ApiLiteModule> Modules
    {
        get { lock (Gate) return [.. modules]; }
    }

    public static IReadOnlyList<ApiLiteMcpHostRegistration> McpHosts
    {
        get { lock (Gate) return [.. mcpHosts]; }
    }
}
