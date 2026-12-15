using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DistributorStartTests
{
    private static ServiceProvider Build(Action<IServiceCollection> register, bool validateScopes = false)
    {
        var services = new ServiceCollection().AddLogging().AddApiLite();
        register(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = validateScopes });
    }

    private static IMcpSignalDistributor Silent() => new DelegateDistributor((_, _) => { });

    private static async Task<string> RefusedAsync(Action<IServiceCollection> register, bool validateScopes = false)
    {
        using var provider = Build(register, validateScopes);
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => StartedServices.CycleAsync(provider));
        return refusal.Message;
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the distributor is built at application start, with nothing "
                        + "published, and may take the receiver")]
    public async Task The_distributor_is_built_at_start()
    {
        var taken = new List<McpSignalReceiver>();
        using var provider = Build(services => services.AddSingleton<IMcpSignalDistributor>(built =>
        {
            taken.Add(built.GetRequiredService<McpSignalReceiver>());
            return Silent();
        }));

        await StartedServices.CycleAsync(provider);

        Assert.Same(provider.GetRequiredService<McpSignalReceiver>(), Assert.Single(taken));
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a distributor beside a host's own in-memory signal would never be "
                        + "called, so the start fails and names both")]
    public async Task An_own_signal_with_a_distributor_fails_the_start()
    {
        var message = await RefusedAsync(services => services
            .Replace(ServiceDescriptor.Singleton<IMcpChangeSignal>(new InMemoryMcpChangeSignal(256)))
            .AddSingleton(Silent()));

        Assert.Contains(nameof(IMcpSignalDistributor), message, StringComparison.Ordinal);
        Assert.Contains(nameof(InMemoryMcpChangeSignal), message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a distributor with no change signal at all fails the start")]
    public async Task No_signal_with_a_distributor_fails_the_start()
    {
        var message = await RefusedAsync(services =>
        {
            services.RemoveAll<IMcpChangeSignal>();
            services.AddSingleton(Silent());
        });

        Assert.Contains(nameof(IMcpSignalDistributor), message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a distributor the container cannot build fails the start")]
    public async Task A_distributor_that_cannot_be_built_fails_the_start()
    {
        var missing = await RefusedAsync(services => services.AddSingleton<IMcpSignalDistributor>(
            built => built.GetRequiredService<DelegateDistributor>()));
        var scoped = await RefusedAsync(
            services => services.AddScoped<IMcpSignalDistributor>(_ => Silent()), validateScopes: true);

        Assert.Contains(nameof(DelegateDistributor), missing, StringComparison.Ordinal);
        Assert.Contains(nameof(IMcpSignalDistributor), scoped, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] without a distributor the start asks nothing of a host's own signal")]
    public async Task Without_a_distributor_the_start_passes()
    {
        var signal = new HeldSignal();
        using var provider = Build(services => services.Replace(ServiceDescriptor.Singleton<IMcpChangeSignal>(signal)));

        await StartedServices.CycleAsync(provider);

        Assert.Equal(0, signal.Asked);
    }
}
