using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Neemle.ApiLite;

internal static class McpServices
{
    internal static void Add(IServiceCollection services)
    {
        services.TryAddSingleton(provider => new McpBaseCatalogue(provider));
        services.TryAddSingleton<IMcpToolRegistry>(provider => new InMemoryMcpToolRegistry(
            provider.GetRequiredService<McpBaseCatalogue>().Read,
            () => provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuthorizer))));
        services.TryAddSingleton(_ => new McpIndexCache());
    }
}
