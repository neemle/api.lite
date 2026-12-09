using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthFixtureHostBuilderTests
{
    [Fact(DisplayName = "[UC-029] the host builder registers the fake providers per surface, in the order given, and on both for Both")]
    public void Providers_are_registered_per_surface()
    {
        var r = new FakeAuthenticationProvider("r");
        var m1 = new FakeAuthenticationProvider("m1");
        var m2 = new FakeAuthenticationProvider("m2");
        var shared = new FakeAuthenticationProvider("shared");

        using var host = new AuthFixtureHostBuilder().Rest(r).Mcp(m1, m2).Both(shared).Build();
        var options = host.GetRequiredService<ApiLiteOptions>();

        Assert.Equal(["shared", "r"], options.Auth.Rest.Providers.Select(p => p.Name));
        Assert.Equal(["shared", "m1", "m2"], options.Auth.Mcp.Providers.Select(p => p.Name));
        Assert.Same(shared, options.Auth.Rest.Providers[0]);
        Assert.Same(shared, options.Auth.Mcp.Providers[0]);
    }

    [Fact(DisplayName = "[UC-029] the host builder's clock is resolved as the TimeProvider, and without one the system clock is")]
    public void The_clock_is_resolved()
    {
        var time = new ManualTimeProvider();

        using var manual = new AuthFixtureHostBuilder().WithTime(time).Build();
        using var system = new AuthFixtureHostBuilder().Build();

        Assert.Same(time, manual.GetRequiredService<TimeProvider>());
        Assert.Same(TimeProvider.System, system.GetRequiredService<TimeProvider>());
    }

    [Fact(DisplayName = "[UC-029] the host builder applies a configure to the options and can add to a services collection the caller owns")]
    public void Configure_and_services_are_applied()
    {
        var own = new ServiceCollection().AddSingleton("marker");

        using var host = new AuthFixtureHostBuilder()
            .Mcp(new FakeAuthenticationProvider("m"))
            .Configure(o => o.Auth.ProviderTimeout = TimeSpan.FromSeconds(9))
            .Services(own)
            .BuildServiceProvider();

        Assert.Equal(TimeSpan.FromSeconds(9), host.GetRequiredService<ApiLiteOptions>().Auth.ProviderTimeout);
        Assert.Equal("marker", host.GetRequiredService<string>());
    }
}
