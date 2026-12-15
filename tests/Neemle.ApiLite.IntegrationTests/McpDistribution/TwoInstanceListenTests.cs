using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class TwoInstanceListenTests : IAsyncLifetime
{
    private DistributedHost a = null!;

    private DistributedHost b = null!;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await a.DisposeAsync();
        await b.DisposeAsync();
    }

    private async Task StartAsync(bool distributed)
    {
        a = await DistributedHost.StartAsync(services => Distribute(services, distributed, () => b.Receiver));
        b = await DistributedHost.StartAsync(services => Distribute(services, distributed, () => a.Receiver));
    }

    private static void Distribute(IServiceCollection services, bool distributed, Func<McpSignalReceiver> peer)
    {
        if (distributed) services.AddSingleton<IMcpSignalDistributor>(new ForwardingDistributor(peer));
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC1 AC7] with a distributor a mutation on A reaches the listen "
                        + "stream on B, once on each instance")]
    public async Task With_a_distributor_the_other_stream_is_told()
    {
        await StartAsync(distributed: true);
        using var onA = await a.ListenAsync();
        using var onB = await b.ListenAsync();
        await DistributedHost.FrameAsync(onA);
        await DistributedHost.FrameAsync(onB);

        a.Tools.Add(DistributedHost.Tool());

        Assert.Equal(DistributedHost.Notification(1), await DistributedHost.FrameAsync(onA));
        Assert.Equal(DistributedHost.Notification(1), await DistributedHost.FrameAsync(onB));
        Assert.StartsWith(DistributedHost.Completed(1), await b.EndAsync(onB), StringComparison.Ordinal);
        Assert.StartsWith(DistributedHost.Completed(1), await a.EndAsync(onA), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC7] without a distributor the stream on B misses a mutation on A: "
                        + "the documented limit")]
    public async Task Without_a_distributor_the_other_stream_is_not_told()
    {
        await StartAsync(distributed: false);
        using var onA = await a.ListenAsync();
        using var onB = await b.ListenAsync();
        await DistributedHost.FrameAsync(onA);
        await DistributedHost.FrameAsync(onB);

        a.Tools.Add(DistributedHost.Tool());

        Assert.Equal(DistributedHost.Notification(1), await DistributedHost.FrameAsync(onA));
        Assert.StartsWith(DistributedHost.Completed(1), await b.EndAsync(onB), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC6] the port carries the signal only: B is notified but lists A's "
                        + "tool only after the host applies the mutation to B's registry")]
    public async Task Only_the_signal_is_distributed()
    {
        await StartAsync(distributed: true);
        using var onB = await b.ListenAsync();
        await DistributedHost.FrameAsync(onB);

        a.Tools.Add(DistributedHost.Tool());
        Assert.Equal(DistributedHost.Notification(1), await DistributedHost.FrameAsync(onB));
        var before = await b.AnswerAsync("tools/list");
        b.Tools.Add(DistributedHost.Tool());
        var after = await b.AnswerAsync("tools/list");

        Assert.Contains("\"echo\"", before, StringComparison.Ordinal);
        Assert.DoesNotContain("apil100_runtime", before, StringComparison.Ordinal);
        Assert.Contains("apil100_runtime", after, StringComparison.Ordinal);
    }
}
