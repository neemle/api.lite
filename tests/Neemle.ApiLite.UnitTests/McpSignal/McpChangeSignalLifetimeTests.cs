using Xunit;

namespace Neemle.ApiLite.Tests;

// AC4 of APIL-81: a subscription is released by disposing it, and nothing else keeps it.
[Trait("Layer", "Unit")]
public class McpChangeSignalLifetimeTests
{
    [Fact(DisplayName = "[APIL-81] AC4 disposing a subscription removes it: after 10000 subscribe and dispose "
                        + "cycles the subscriber count is 0")]
    public void Ten_thousand_cycles_leave_no_subscriber()
    {
        var signal = new InMemoryMcpChangeSignal();

        for (var i = 0; i < 10000; i++)
        {
            using var subscription = signal.Subscribe(_ => { });
            Assert.Equal(1, signal.SubscriberCount);
        }

        Assert.Equal(0, signal.SubscriberCount);
    }

    [Fact(DisplayName = "[APIL-81] AC4 disposing one subscription leaves the others, and disposing twice removes "
                        + "only once")]
    public async Task Dispose_removes_exactly_its_own_subscription()
    {
        var signal = new InMemoryMcpChangeSignal();
        var told = new TaskCompletionSource();
        var first = signal.Subscribe(_ => { });
        using var second = signal.Subscribe(_ => told.TrySetResult());
        var third = signal.Subscribe(_ => { });

        first.Dispose();
        first.Dispose();
        Assert.Equal(2, signal.SubscriberCount);
        third.Dispose();
        Assert.Equal(1, signal.SubscriberCount);
        signal.Publish(McpSignalKind.ToolsChanged);

        await told.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact(DisplayName = "[APIL-81] a disposed subscription is not called by a later publication")]
    public async Task A_disposed_subscription_is_not_called()
    {
        var signal = new InMemoryMcpChangeSignal();
        var calls = 0;
        var kept = new TaskCompletionSource();
        signal.Subscribe(_ => Interlocked.Increment(ref calls)).Dispose();
        using var marker = signal.Subscribe(_ => kept.TrySetResult());

        signal.Publish(McpSignalKind.ToolsChanged);
        await kept.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, Volatile.Read(ref calls));
    }

    [Fact(DisplayName = "[APIL-81] a null handler is refused")]
    public void A_null_handler_is_refused()
    {
        var signal = new InMemoryMcpChangeSignal();

        Assert.Throws<ArgumentNullException>(() => signal.Subscribe(null!));
        Assert.Equal(0, signal.SubscriberCount);
    }
}
