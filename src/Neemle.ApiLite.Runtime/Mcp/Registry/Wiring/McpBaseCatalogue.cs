using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpBaseCatalogue(IServiceProvider provider)
{
    private ApiLiteMcpHostRegistration? mapped;

    internal void Bind(ApiLiteMcpHostRegistration host) => mapped = host;

    internal McpHost Create(IServiceProvider services) => Host?.Create(services) ?? new NoHost();

    // The host the catalogue reads: the one the endpoint bound, else the only one registered, else none.
    internal ApiLiteMcpHostRegistration? Host => mapped ?? (ApiLiteRegistry.McpHosts is [var only] ? only : null);

    internal IReadOnlyList<McpToolSpec> Read()
    {
        var host = Host;
        if (host is null) return [];
        using var scope = provider.CreateScope();
        return host.Create(scope.ServiceProvider).BaseTools;
    }

    private sealed class NoHost : McpHost;
}
