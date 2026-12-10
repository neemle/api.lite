using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The start-up check asks whether a service is registered. The facade is registered for every host, so for the
// IAuthenticator it answers false while the facade is the one in force: a host with neither its own authenticator nor a
// provider is still refused, naming IAuthenticator.
internal sealed class FacadeAwareServiceCheck(IServiceProviderIsService inner, FacadeRegistration facade) : IServiceProviderIsService
{
    public bool IsService(Type serviceType) =>
        inner.IsService(serviceType) && !(serviceType == typeof(IAuthenticator) && facade.IsActive);
}
