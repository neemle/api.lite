using Xunit;

namespace Neemle.ApiLite.Tests;

// AC3 of APIL-81 and the delivery rules around it. A subscriber runs on a pump of its own, so none of these tests
// waits for a duration: a blocked subscriber is a TaskCompletionSource nobody completes, and the 10 second token is
// only the detector that turns a hang into a failure.
[Trait("Layer", "Unit")]
public class McpChangeSignalIsolationTests
{
    private static CancellationTokenSource Detector() => new(TimeSpan.FromSeconds(10));

    // Publish runs on a thread of its own and is awaited under the detector, so a Publish that waits for a subscriber
    // fails the test at the detector instead of hanging the run.
    private static Task PublishAsync(InMemoryMcpChangeSignal signal, CancellationToken detector) =>
        Task.Factory.StartNew(() => signal.Publish(McpSignalKind.ToolsChanged), TaskCreationOptions.LongRunning)
            .WaitAsync(detector);

    private static void Eventually(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)));

    [Fact(DisplayName = "[APIL-81][SEC][UC-044] AC3 a subscriber that throws and one that blocks never completing do "
                        + "not stop a healthy subscriber from observing the signal, and Publish returns without "
                        + "throwing while both are still failing or blocked")]
    public async Task A_throwing_and_a_blocked_subscriber_isolate_from_a_healthy_one()
    {
        var signal = new InMemoryMcpChangeSignal();
        var neverCompleted = new TaskCompletionSource();
        var blockerEntered = new TaskCompletionSource();
        var healthy = new TaskCompletionSource<McpSignalKind>();
        signal.Subscribe(_ => throw new InvalidOperationException("a failing subscriber"));
        signal.Subscribe(_ =>
        {
            blockerEntered.TrySetResult();
            neverCompleted.Task.Wait();
        });
        signal.Subscribe(kind => healthy.TrySetResult(kind));
        using var detector = Detector();
        try
        {
            var publishing = Task.Factory.StartNew(
                () => signal.Publish(McpSignalKind.ToolsChanged), TaskCreationOptions.LongRunning);

            await publishing.WaitAsync(detector.Token);
            Assert.Equal(McpSignalKind.ToolsChanged, await healthy.Task.WaitAsync(detector.Token));
            await blockerEntered.Task.WaitAsync(detector.Token);

            Assert.False(neverCompleted.Task.IsCompleted);
            Eventually(() => signal.FailedCount == 1);
            Assert.Equal(0, signal.DroppedCount);
        }
        finally
        {
            neverCompleted.TrySetResult();
        }
    }

    [Fact(DisplayName = "[APIL-81] a subscriber's calls are serial and in order: a second signal waits for the first "
                        + "call to return and none overlaps")]
    public async Task One_subscriber_is_called_serially_and_in_order()
    {
        var signal = new InMemoryMcpChangeSignal();
        var firstEntered = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var done = new TaskCompletionSource();
        var active = 0;
        var overlapped = false;
        var calls = 0;
        signal.Subscribe(_ =>
        {
            if (Interlocked.Increment(ref active) > 1) overlapped = true;
            var n = Interlocked.Increment(ref calls);
            if (n == 1)
            {
                firstEntered.TrySetResult();
                releaseFirst.Task.Wait();
            }
            if (n == 3) done.TrySetResult();
            Interlocked.Decrement(ref active);
        });
        using var detector = Detector();
        try
        {
            await PublishAsync(signal, detector.Token);
            await firstEntered.Task.WaitAsync(detector.Token);
            await PublishAsync(signal, detector.Token);
            await PublishAsync(signal, detector.Token);
            releaseFirst.SetResult();
            await done.Task.WaitAsync(detector.Token);

            Assert.False(overlapped);
            Assert.Equal(3, calls);
            Assert.Equal(0, signal.DroppedCount);
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }

    [Fact(DisplayName = "[APIL-81] the pending queue of a subscriber is bounded: while one call is blocked only the "
                        + "limit is kept, the overflow is dropped and counted, and what was kept is delivered")]
    public async Task A_full_queue_drops_and_counts_the_overflow()
    {
        var signal = new InMemoryMcpChangeSignal(2);
        var firstEntered = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var delivered = new TaskCompletionSource();
        var calls = 0;
        signal.Subscribe(_ =>
        {
            var n = Interlocked.Increment(ref calls);
            if (n == 1)
            {
                firstEntered.TrySetResult();
                releaseFirst.Task.Wait();
            }
            else if (n == 3)
            {
                delivered.TrySetResult();
            }
        });
        using var detector = Detector();
        try
        {
            await PublishAsync(signal, detector.Token);
            await firstEntered.Task.WaitAsync(detector.Token);
            for (var i = 0; i < 5; i++) await PublishAsync(signal, detector.Token);
            Assert.Equal(3, signal.DroppedCount);
            releaseFirst.SetResult();
            await delivered.Task.WaitAsync(detector.Token);

            Eventually(() => Volatile.Read(ref calls) == 3);
            Assert.Equal(3, signal.DroppedCount);
            Assert.Equal(0, signal.FailedCount);
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }

    [Fact(DisplayName = "[APIL-81] a dropped signal of a slow subscriber is not dropped for the others")]
    public async Task A_slow_subscriber_drops_only_its_own()
    {
        var signal = new InMemoryMcpChangeSignal(1);
        var slowEntered = new TaskCompletionSource();
        var neverCompleted = new TaskCompletionSource();
        using var fast = new SemaphoreSlim(0);
        signal.Subscribe(_ =>
        {
            slowEntered.TrySetResult();
            neverCompleted.Task.Wait();
        });
        signal.Subscribe(_ => fast.Release());
        using var detector = Detector();
        try
        {
            await PublishAsync(signal, detector.Token);
            await slowEntered.Task.WaitAsync(detector.Token);
            await fast.WaitAsync(detector.Token);
            for (var i = 0; i < 3; i++)
            {
                await PublishAsync(signal, detector.Token);
                await fast.WaitAsync(detector.Token);
            }

            Assert.Equal(2, signal.DroppedCount);
        }
        finally
        {
            neverCompleted.TrySetResult();
        }
    }

    [Fact(DisplayName = "[APIL-81] a subscription disposed while a call is in flight gets no further call: what was "
                        + "queued behind it is discarded")]
    public async Task Disposing_discards_the_queued_signals()
    {
        var signal = new InMemoryMcpChangeSignal();
        var firstEntered = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var returned = new TaskCompletionSource();
        var calls = 0;
        var subscription = signal.Subscribe(_ =>
        {
            if (Interlocked.Increment(ref calls) != 1) return;
            firstEntered.TrySetResult();
            releaseFirst.Task.Wait();
            returned.TrySetResult();
        });
        var after = new TaskCompletionSource();
        using var detector = Detector();
        try
        {
            await PublishAsync(signal, detector.Token);
            await firstEntered.Task.WaitAsync(detector.Token);
            await PublishAsync(signal, detector.Token);
            await PublishAsync(signal, detector.Token);
            subscription.Dispose();
            releaseFirst.SetResult();
            await returned.Task.WaitAsync(detector.Token);
            using var marker = signal.Subscribe(_ => after.TrySetResult());
            await PublishAsync(signal, detector.Token);
            await after.Task.WaitAsync(detector.Token);

            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            releaseFirst.TrySetResult();
        }
    }

    [Fact(DisplayName = "[APIL-81] with no subscriber a publication is dropped, and a later subscriber is not told "
                        + "of it (at most once, not durable)")]
    public async Task A_signal_with_no_subscriber_is_not_replayed()
    {
        var signal = new InMemoryMcpChangeSignal();
        var calls = 0;
        var told = new TaskCompletionSource();

        signal.Publish(McpSignalKind.ToolsChanged);
        using var subscription = signal.Subscribe(_ =>
        {
            Interlocked.Increment(ref calls);
            told.TrySetResult();
        });
        using var detector = Detector();
        signal.Publish(McpSignalKind.ToolsChanged);
        await told.Task.WaitAsync(detector.Token);

        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Equal(0, signal.DroppedCount);
    }

    [Fact(DisplayName = "[APIL-81] the queue limit must be at least one")]
    public void The_queue_limit_is_positive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryMcpChangeSignal(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryMcpChangeSignal(-1));
        Assert.Equal(64, InMemoryMcpChangeSignal.DefaultPendingLimit);
        _ = new InMemoryMcpChangeSignal(1);
    }
}
