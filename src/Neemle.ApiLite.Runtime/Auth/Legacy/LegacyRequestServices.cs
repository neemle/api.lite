using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// What a request's services are once the step has run for a host that registered its own IAuthenticator: the request's
// own provider, except that the IAuthenticator is the facade. A registration cannot make the facade win when the host
// registers after AddApiLite (the host's descriptor is last), so the swap is made per request. Only the non-keyed
// IAuthenticator is answered here; every other service, keyed ones, IServiceProviderIsService and scopes included, is
// the inner provider's own answer, and the container's root still yields the host's authenticator.
internal sealed class LegacyRequestServices(IServiceProvider inner, IAuthenticator facade)
    : IServiceProvider, ISupportRequiredService, IKeyedServiceProvider
{
    public object? GetService(Type serviceType) => serviceType == typeof(IAuthenticator) ? facade : inner.GetService(serviceType);

    public object GetRequiredService(Type serviceType) =>
        serviceType == typeof(IAuthenticator) ? facade : ServiceProviderServiceExtensions.GetRequiredService(inner, serviceType);

    public object? GetKeyedService(Type serviceType, object? serviceKey) =>
        ServiceProviderKeyedServiceExtensions.GetKeyedService(inner, serviceType, serviceKey);

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey) =>
        ServiceProviderKeyedServiceExtensions.GetRequiredKeyedService(inner, serviceType, serviceKey);
}
