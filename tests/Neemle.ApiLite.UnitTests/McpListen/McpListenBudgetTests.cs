using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpListenBudgetTests
{
    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC10] two opens released together with one slot left are granted "
                        + "exactly one lease")]
    public async Task One_slot_is_granted_once()
    {
        using var arrived = new CountdownEvent(2);
        using var release = new ManualResetEventSlim();
        var armed = false;
        var budget = new McpStreamBudget(2, () =>
        {
            if (!Volatile.Read(ref armed) || release.IsSet) return;
            arrived.Signal();
            Assert.True(release.Wait(McpListenRig.Detector));
        });
        Assert.NotNull(budget.TryAcquire("first"));
        Volatile.Write(ref armed, true);

        var opens = new[] { "a", "b" }
            .Select(key => Task.Factory.StartNew(() => budget.TryAcquire(key), TaskCreationOptions.LongRunning))
            .ToArray();
        Assert.True(arrived.Wait(McpListenRig.Detector));
        release.Set();
        var leases = await Task.WhenAll(opens).WaitAsync(McpListenRig.Detector);

        Assert.Single(leases, lease => lease is not null);
        Assert.Equal(2, budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC10] a lease disposed twice frees one slot")]
    public void A_lease_releases_once()
    {
        var budget = new McpStreamBudget(2);
        var first = budget.TryAcquire("a")!;
        Assert.NotNull(budget.TryAcquire("a"));
        Assert.Null(budget.TryAcquire("b"));

        first.Dispose();
        first.Dispose();

        Assert.Equal(1, budget.Taken);
        Assert.NotNull(budget.TryAcquire("b"));
        Assert.Null(budget.TryAcquire("b"));
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96 AC10] the stream limits refuse a value that is not over zero")]
    [InlineData(0)]
    [InlineData(-1)]
    public void The_limits_are_over_zero(int value)
    {
        var options = new McpOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxStreams = value);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.StreamQueueFrames = value);
        Assert.Equal((100, 64), (options.MaxStreams, options.StreamQueueFrames));
        options.MaxStreams = 1;
        options.StreamQueueFrames = 1;
        Assert.Equal((1, 1), (options.MaxStreams, options.StreamQueueFrames));
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96 AC10] AddApiLite builds the one budget from MaxStreams and the one "
                        + "registry, and registers the listen handler")]
    public void Services_hold_the_budget_the_registry_and_the_handler()
    {
        using var provider = new ServiceCollection()
            .AddApiLite(options => options.Mcp.MaxStreams = 1)
            .BuildServiceProvider();

        var budget = provider.GetRequiredService<McpStreamBudget>();
        var registry = provider.GetRequiredService<McpListenRegistry>();
        var table = provider.GetRequiredService<McpModernMethodTable>();

        Assert.NotNull(budget.TryAcquire("a"));
        Assert.Null(budget.TryAcquire("a"));
        Assert.False(registry.Stopping.CanBeCanceled);
        Assert.True(table.TryGet("subscriptions/listen", out var handler));
        Assert.Equal((McpModernHandler)McpSubscriptionsListen.HandleAsync, handler);
    }
}
