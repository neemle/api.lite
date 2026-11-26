using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

public sealed record ApiLiteRequirement(Type Service, string NeededBy);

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

public sealed record ApiLiteMcpHostRegistration(string Assembly, string Host, Func<IServiceProvider, McpHost> Create);

public static class ApiLiteRegistry
{
    private static readonly Lock Gate = new();
    private static readonly List<ApiLiteModule> modules = [];
    private static readonly List<ApiLiteMcpHostRegistration> mcpHosts = [];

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
