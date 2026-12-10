using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// Whether the IAuthenticator the host will get is the facade AddApiLite registered, read from the registrations
// themselves (the last one wins), so asking never builds a host service.
internal sealed class FacadeRegistration(IServiceCollection services)
{
    internal bool IsActive =>
        services.LastOrDefault(d => d.ServiceType == typeof(IAuthenticator))?.ImplementationType == typeof(ProviderChainAuthenticator);
}
