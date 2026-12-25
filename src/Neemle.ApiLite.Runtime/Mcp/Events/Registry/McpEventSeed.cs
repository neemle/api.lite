using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The event types the host declares, registered once when the MCP path is mapped, as one batch: one that is refused
// leaves none of them registered and stops the start.
internal static class McpEventSeed
{
    internal static void Register(IServiceProvider services, ApiLiteMcpHostRegistration host, ApiLiteOptions options)
    {
        if (!McpEventsGate.Offered(services, options)) return;
        using var scope = services.CreateScope();
        var declared = host.Create(scope.ServiceProvider).DeclaredEventTypes;
        if (declared.Count == 0) return;
        var authorizer = services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IAuthorizer));
        var registry = services.GetRequiredService<IMcpEventTypeRegistry>();
        // MUTANT AC6 (a): a declaration that is refused is dropped silently.
        foreach (var type in declared)
        {
            try
            {
                registry.Add(Startable(type, options.Mcp.EventDelivery, authorizer));
            }
            catch (McpRegistryException)
            {
            }
        }
    }

    // A type that declares no delivery takes the host's; a permission nobody can be asked about stops the start.
    private static McpEventType Startable(McpEventType type, McpEventDelivery enabled, bool authorizer)
    {
        if (!authorizer && type.Security is { Access.Kind: McpAccessKind.Permission })
            throw McpEventTypeValidation.Refused(type.Name, "declares a permission and no IAuthorizer is registered");
        return type.Delivery == 0 ? type with { Delivery = enabled } : type;
    }
}
