using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class AuthFixtureHostBuilder
{
    private readonly List<IAuthenticationProvider> rest = [];
    private readonly List<IAuthenticationProvider> mcp = [];
    private readonly List<IAuthenticationProvider> both = [];
    private readonly List<Action<ApiLiteOptions>> configure = [];
    private TimeProvider? time;

    public AuthFixtureHostBuilder Rest(params IAuthenticationProvider[] providers)
    {
        rest.AddRange(providers);
        return this;
    }

    public AuthFixtureHostBuilder Mcp(params IAuthenticationProvider[] providers)
    {
        mcp.AddRange(providers);
        return this;
    }

    public AuthFixtureHostBuilder Both(params IAuthenticationProvider[] providers)
    {
        both.AddRange(providers);
        return this;
    }

    public AuthFixtureHostBuilder Configure(Action<ApiLiteOptions> options)
    {
        configure.Add(options);
        return this;
    }

    public AuthFixtureHostBuilder WithTime(TimeProvider provider)
    {
        time = provider;
        return this;
    }

    public IServiceCollection Services(IServiceCollection? services = null)
    {
        services ??= new ServiceCollection().AddLogging();
        if (time is not null)
        {
            services.AddSingleton(time);
        }

        return services.AddApiLite(options =>
        {
            foreach (var provider in both) options.Auth.Use(provider);
            foreach (var provider in rest) options.Auth.Rest.Use(provider);
            foreach (var provider in mcp) options.Auth.Mcp.Use(provider);
            foreach (var action in configure) action(options);
        });
    }

    public ServiceProvider Build() => Services().BuildServiceProvider();
}
