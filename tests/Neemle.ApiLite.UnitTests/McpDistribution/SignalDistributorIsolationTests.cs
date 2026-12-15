using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SignalDistributorIsolationTests
{
    private static TaskCompletionSource Source() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Task<T> Apart<T>(Func<T> work) =>
        Task.Factory.StartNew(work, TaskCreationOptions.LongRunning).WaitAsync(DistributionInstance.Detector);

    private static Task<bool> PublishApart(InMemoryMcpChangeSignal signal) => Apart(() =>
    {
        signal.Publish(McpSignalKind.ToolsChanged);
        return true;
    });

    private static void Eventually(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, DistributionInstance.Detector));

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC4] a throwing distributor: the mutation returns with the version "
                        + "advanced, local subscribers are told and each failure is counted")]
    public async Task A_throwing_distributor_changes_nothing_locally()
    {
        using var a = DistributionInstance.With(
            new DelegateDistributor((_, _) => throw new InvalidOperationException("bus down")));

        Assert.Equal(1, a.Tools.Add(Tool("runtime.a")));
        Assert.Equal(McpSignalKind.ToolsChanged, await a.NextAsync());
        Assert.Equal(2, a.Tools.Add(Tool("runtime.b")));
        Assert.Equal(McpSignalKind.ToolsChanged, await a.NextAsync());

        Assert.Equal(2, a.Tools.Version);
        Eventually(() => a.Signal.FailedCount == 2);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC4] a distributor blocked on a never-completed task: the mutation "
                        + "returns and local subscribers are told while the transport is still blocked")]
    public async Task A_blocked_distributor_blocks_nothing_locally()
    {
        var entered = Source();
        var release = Source();
        using var a = DistributionInstance.With(new DelegateDistributor((_, _) =>
        {
            entered.TrySetResult();
            release.Task.Wait();
        }));
        try
        {
            Assert.Equal(1, await Apart(() => a.Tools.Add(Tool("runtime.a"))));
            Assert.Equal(McpSignalKind.ToolsChanged, await a.NextAsync());
            await entered.Task.WaitAsync(DistributionInstance.Detector);
            Assert.Equal(2, await Apart(() => a.Tools.Add(Tool("runtime.b"))));
            Assert.Equal(McpSignalKind.ToolsChanged, await a.NextAsync());

            Assert.False(release.Task.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a blocked distributor keeps a bounded queue, the overflow is counted, "
                        + "and it is not one of the subscribers")]
    public async Task A_blocked_distributor_has_a_bounded_queue()
    {
        var entered = Source();
        var release = Source();
        var signal = new InMemoryMcpChangeSignal(
            (_, _) =>
            {
                entered.TrySetResult();
                release.Task.Wait();
            },
            McpRandomSource.Default, 1);
        try
        {
            await PublishApart(signal);
            await entered.Task.WaitAsync(DistributionInstance.Detector);
            await PublishApart(signal);
            await PublishApart(signal);

            Assert.Equal(1, signal.DroppedCount);
            Assert.Equal(0, signal.SubscriberCount);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the distributor does not run in the publisher's ambient context")]
    public async Task Nothing_ambient_reaches_the_transport()
    {
        var ambient = new AsyncLocal<string?>();
        var seen = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var signal = new InMemoryMcpChangeSignal(
            (_, _) => seen.TrySetResult(ambient.Value), McpRandomSource.Default);
        ambient.Value = "the publisher's request";

        signal.Publish(McpSignalKind.ToolsChanged);

        Assert.Null(await seen.Task.WaitAsync(DistributionInstance.Detector));
        Assert.False(ExecutionContext.IsFlowSuppressed());
        Assert.Equal("the publisher's request", ambient.Value);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a publisher that already suppresses the context flow publishes without "
                        + "an error and keeps its own suppression")]
    public async Task A_suppressed_publisher_publishes()
    {
        var seen = Source();
        var signal = new InMemoryMcpChangeSignal((_, _) => seen.TrySetResult(), McpRandomSource.Default);
        bool stillSuppressed;

        using (ExecutionContext.SuppressFlow())
        {
            signal.Publish(McpSignalKind.ToolsChanged);
            stillSuppressed = ExecutionContext.IsFlowSuppressed();
        }

        Assert.True(stillSuppressed);
        await seen.Task.WaitAsync(DistributionInstance.Detector);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] publishing with the execution context flow already suppressed throws "
                        + "nothing")]
    public void Publishing_with_flow_suppressed_does_not_throw()
    {
        var signal = new InMemoryMcpChangeSignal((_, _) => { }, new FixedRandomSource(1));

        using (ExecutionContext.SuppressFlow())
            Assert.Null(Record.Exception(() => signal.Publish(McpSignalKind.ToolsChanged)));
    }
}
