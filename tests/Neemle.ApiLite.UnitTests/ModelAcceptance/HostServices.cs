using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class HostServices
{
    internal static IServiceCollection Of(GateBuild build, bool registered)
    {
        var services = new ServiceCollection().AddApiLite();
        services.AddSingleton<IAuthenticator>(new EndpointRuntimeHarness.StubAuthenticator("x"));
        services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(true));
        if (!registered) return services;
        services.AddSingleton(build.Type(build.Shape.Access));
        services.AddSingleton(build.Type(build.Shape.Audit));
        return services;
    }
}
