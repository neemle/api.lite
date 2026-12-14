using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c) R1: the decorator answers the facade for IAuthenticator and forwards everything else, keyed services,
// IServiceProviderIsService and scopes included.
[Trait("Layer", "Unit")]
public sealed class LegacyDecoratorTests
{
    private sealed class Probe;

    private sealed class Other(string name)
    {
        internal string Name { get; } = name;
    }

    private sealed class Facade : IAuthenticator
    {
        public string? Authenticate(Microsoft.AspNetCore.Http.HttpContext ctx) => "facade";
    }

    private sealed class PlainProvider(IServiceProvider inner) : IServiceProvider
    {
        public object? GetService(Type serviceType) => inner.GetService(serviceType);
    }

    private static (IServiceProvider Scope, LegacyRequestServices Wrapped, Facade Facade, CountingAuthenticator Host) Wrap()
    {
        var host = new CountingAuthenticator("host");
        var services = new ServiceCollection()
            .AddSingleton<IAuthenticator>(host)
            .AddKeyedSingleton<IAuthenticator>("k", (_, _) => host)
            .AddKeyedSingleton("a", new Other("a"))
            .AddKeyedSingleton("b", new Other("b"))
            .AddScoped<Probe>()
            .BuildServiceProvider();
        var scope = services.CreateScope().ServiceProvider;
        var facade = new Facade();
        return (scope, new LegacyRequestServices(scope, facade), facade, host);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 R1] IAuthenticator is the facade through GetService and through GetRequiredService, and the inner provider still yields the host's")]
    public void The_facade_answers_for_the_authenticator()
    {
        var (scope, wrapped, facade, host) = Wrap();

        Assert.Same(facade, wrapped.GetService(typeof(IAuthenticator)));
        Assert.Same(facade, wrapped.GetRequiredService(typeof(IAuthenticator)));
        Assert.Same(facade, wrapped.GetRequiredService<IAuthenticator>());
        Assert.Same(facade, ((IServiceProvider)wrapped).GetService<IAuthenticator>());
        Assert.Same(host, scope.GetRequiredService<IAuthenticator>());
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 R1] every other service is forwarded to the request's own provider, scoped lifetimes included")]
    public void Other_services_are_forwarded()
    {
        var (scope, wrapped, _, _) = Wrap();

        Assert.Same(scope.GetRequiredService<Probe>(), wrapped.GetRequiredService<Probe>());
        Assert.Same(scope.GetService<Probe>(), wrapped.GetService(typeof(Probe)));
        Assert.Null(wrapped.GetService(typeof(Other)));
        Assert.Throws<InvalidOperationException>(() => wrapped.GetRequiredService<Other>());
        Assert.Same(scope.GetRequiredService<IServiceScopeFactory>(), wrapped.GetRequiredService<IServiceScopeFactory>());
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 R1] IServiceProviderIsService answered through the decorator agrees with the container, for IAuthenticator too")]
    public void The_registration_check_is_forwarded()
    {
        var (_, wrapped, _, _) = Wrap();
        var check = wrapped.GetRequiredService<IServiceProviderIsService>();

        Assert.True(check.IsService(typeof(IAuthenticator)));
        Assert.True(check.IsService(typeof(Probe)));
        Assert.False(check.IsService(typeof(Other)));
        Assert.True(Assert.IsAssignableFrom<IServiceProviderIsKeyedService>(check).IsKeyedService(typeof(Other), "a"));
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 R1] keyed services are forwarded, including a keyed IAuthenticator, which stays the container's")]
    public void Keyed_services_are_forwarded()
    {
        var (_, wrapped, facade, host) = Wrap();

        Assert.Equal("a", wrapped.GetKeyedService<Other>("a")!.Name);
        Assert.Equal("b", wrapped.GetRequiredKeyedService<Other>("b").Name);
        Assert.Null(wrapped.GetKeyedService<Other>("missing"));
        Assert.Throws<InvalidOperationException>(() => wrapped.GetRequiredKeyedService<Other>("missing"));
        Assert.Same(host, wrapped.GetKeyedService<IAuthenticator>("k"));
        Assert.Same(host, wrapped.GetRequiredKeyedService<IAuthenticator>("k"));
        Assert.NotSame(facade, wrapped.GetRequiredKeyedService<IAuthenticator>("k"));
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 R1] an inner provider without keyed or required-service support is forwarded as the framework forwards it")]
    public void A_plain_inner_provider_is_forwarded()
    {
        var (scope, _, facade, _) = Wrap();
        var wrapped = new LegacyRequestServices(new PlainProvider(scope), facade);

        Assert.Same(scope.GetRequiredService<Probe>(), wrapped.GetRequiredService<Probe>());
        Assert.Throws<InvalidOperationException>(() => wrapped.GetRequiredService<Other>());
        Assert.Throws<InvalidOperationException>(() => wrapped.GetKeyedService<Other>("a"));
        Assert.Throws<InvalidOperationException>(() => wrapped.GetRequiredKeyedService<Other>("a"));
    }
}
