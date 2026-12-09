using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpBaseCatalogue(IServiceProvider provider)
{
    private ApiLiteMcpHostRegistration? mapped;

    internal void Bind(ApiLiteMcpHostRegistration host) => mapped = host;

    internal IReadOnlyList<McpToolSpec> Read()
    {
        var host = mapped ?? (ApiLiteRegistry.McpHosts is [var only] ? only : null);
        if (host is null) return [];
        using var scope = provider.CreateScope();
        return host.Create(scope.ServiceProvider).BaseTools;
    }
}
