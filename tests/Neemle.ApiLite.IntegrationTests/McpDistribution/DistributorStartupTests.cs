using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class DistributorStartupTests
{
    private static Task<DistributedHost> OnAsync(SharedBus bus) => DistributedHost.StartAsync(
        services => services.AddSingleton(bus).AddSingleton<IMcpSignalDistributor, BusDistributor>());

    private static async Task<InvalidOperationException> RefusedStartAsync(Action<IServiceCollection> register)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        register(builder.Services);
        builder.Services.AddApiLite();
        await using var app = builder.Build();
        return await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] an instance that never published receives: its adapter is built at "
                        + "start and its stream is told of a mutation on the other")]
    public async Task An_instance_that_never_published_receives()
    {
        var bus = new SharedBus();
        await using var a = await OnAsync(bus);
        await using var b = await OnAsync(bus);
        using var onB = await b.ListenAsync();
        await DistributedHost.FrameAsync(onB);

        a.Tools.Add(DistributedHost.Tool());

        Assert.Equal(DistributedHost.Notification(1), await DistributedHost.FrameAsync(onB));
        Assert.Equal(2, bus.Subscribers);
        Assert.StartsWith(DistributedHost.Completed(1), await b.EndAsync(onB), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] a distributor that would never be called, or that cannot be built, "
                        + "fails the application start")]
    public async Task An_unusable_distributor_fails_the_start()
    {
        var unused = await RefusedStartAsync(services => services
            .AddSingleton<IMcpChangeSignal>(new InMemoryMcpChangeSignal(256))
            .AddSingleton<IMcpSignalDistributor>(new ForwardingDistributor(() => null!)));
        var unbuildable = await RefusedStartAsync(services => services.AddSingleton<IMcpSignalDistributor>(
            built => built.GetRequiredService<BusDistributor>()));

        Assert.Contains(nameof(IMcpSignalDistributor), unused.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(BusDistributor), unbuildable.Message, StringComparison.Ordinal);
    }
}
