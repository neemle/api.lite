using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SignalDistributorWiringTests
{
    [Fact(DisplayName = "[UC-044] [APIL-100 AC3] with no distributor registered a mutation is delivered once, nothing "
                        + "fails, and a received signal is still delivered")]
    public async Task Without_a_distributor_the_signal_is_local()
    {
        using var alone = new DistributionInstance();

        alone.Tools.Add(Tool("runtime.a"));
        alone.Receiver.Receive(McpSignalKind.ToolsChanged, Guid.NewGuid());
        alone.Signal.Publish(DistributionInstance.Marker);

        Assert.Equal([McpSignalKind.ToolsChanged, McpSignalKind.ToolsChanged], await alone.HeardUntilMarkerAsync());
        Assert.Equal(0, alone.Signal.FailedCount);
        Assert.Equal(0, alone.Signal.DroppedCount);
        Assert.Null(alone.Services.GetService<IMcpSignalDistributor>());
    }

    [Theory(DisplayName = "[UC-044] [APIL-100] a distributor registered before or after AddApiLite is published to")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_registration_order_does_not_matter(bool first)
    {
        var bus = new PeerDistributor();
        Action<IServiceCollection> register = services => services.AddSingleton<IMcpSignalDistributor>(bus);
        using var a = new DistributionInstance(first ? register : null, first ? null : register);

        a.Tools.Add(Tool("runtime.a"));

        Assert.Equal(McpSignalKind.ToolsChanged, await bus.NextSentAsync());
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a distributor that takes the receiver in its constructor is built and "
                        + "published to")]
    public async Task A_distributor_may_depend_on_the_receiver()
    {
        var told = new TaskCompletionSource<McpSignalReceiver>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var a = new DistributionInstance(after: services => services
            .AddSingleton(told)
            .AddSingleton<IMcpSignalDistributor, ReceivingDistributor>());

        a.Tools.Add(Tool("runtime.a"));

        Assert.Same(a.Receiver, await told.Task.WaitAsync(DistributionInstance.Detector));
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a host that replaced the change signal gets no receiver: the refusal "
                        + "says why")]
    public void A_replaced_signal_has_no_receiver()
    {
        using var provider = new ServiceCollection()
            .AddSingleton<IMcpChangeSignal>(new SyncChangeSignal())
            .AddApiLite()
            .BuildServiceProvider();

        var refusal = Assert.Throws<InvalidOperationException>(
            () => provider.GetRequiredService<McpSignalReceiver>());

        Assert.Contains("IMcpChangeSignal", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(SyncChangeSignal), refusal.Message, StringComparison.Ordinal);
    }
}
