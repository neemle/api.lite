using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// AC6 of APIL-81: AddApiLite registers the in-memory signal with TryAdd, so a signal the host registered, before or
// after AddApiLite, is the one the default registry publishes to.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public class McpChangeSignalWiringTests
{
    private static ServiceProvider Provider(Action<IServiceCollection> before, Action<IServiceCollection> after)
    {
        var services = new ServiceCollection();
        before(services);
        services.AddApiLite();
        after(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact(DisplayName = "[APIL-81] AC6 AddApiLite registers one in-memory signal, and the default registry publishes "
                        + "to it")]
    public async Task The_default_signal_is_the_in_memory_one()
    {
        using var provider = Provider(_ => { }, _ => { });
        var signal = provider.GetRequiredService<IMcpChangeSignal>();
        var told = new TaskCompletionSource();
        using var subscription = signal.Subscribe(_ => told.TrySetResult());

        provider.GetRequiredService<IMcpToolRegistry>().Add(Tool("runtime.a"));
        await told.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsType<InMemoryMcpChangeSignal>(signal);
        Assert.Same(signal, provider.GetRequiredService<IMcpChangeSignal>());
    }

    [Fact(DisplayName = "[APIL-81] AC6 a signal the host registered BEFORE AddApiLite is used instead of the default")]
    public void A_host_signal_registered_first_wins()
    {
        var host = new RecordingSignal(() => 0);
        using var provider = Provider(s => s.AddSingleton<IMcpChangeSignal>(host), _ => { });

        provider.GetRequiredService<IMcpToolRegistry>().Add(Tool("runtime.a"));

        Assert.Same(host, provider.GetRequiredService<IMcpChangeSignal>());
        Assert.Single(host.Published);
    }

    [Fact(DisplayName = "[APIL-81] AC6 a signal the host registered AFTER AddApiLite is used instead of the default")]
    public void A_host_signal_registered_after_wins()
    {
        var host = new RecordingSignal(() => 0);
        using var provider = Provider(_ => { }, s => s.AddSingleton<IMcpChangeSignal>(host));

        provider.GetRequiredService<IMcpToolRegistry>().Add(Tool("runtime.a"));

        Assert.Same(host, provider.GetRequiredService<IMcpChangeSignal>());
        Assert.Single(host.Published);
    }
}
