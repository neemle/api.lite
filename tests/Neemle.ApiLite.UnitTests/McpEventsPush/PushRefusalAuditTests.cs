using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

// APIL-116: a stream opened with no user id on a public type ends when the type comes to need one. The library decides
// that itself, so the fact is handed to the [assembly: ApiLiteDenialAudit] method before the stream is told.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class PushRefusalAuditTests
{
    private const string Private = "[McpEvent(\"private\")] [Authorize] public sealed record PrivateEvent(string Id);";

    private static readonly Lazy<McpSecurityHarness.Built> Declared = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Private), loaded: true));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116] a stream ended for want of a user id is handed to the declared denial "
                        + "audit once: no actor, no entity, the event type's name")]
    public async Task A_stream_ended_for_want_of_a_user_is_handed_over()
    {
        McpSecurityFixtures.Reset();
        using var rig = new PushRig(
            services: services => services.AddSingleton<McpSecurityFixtures.DeclaredAudit>());
        rig.Poll.Services.GetRequiredService<McpBaseCatalogue>().Bind(Declared.Value.Registration);
        var call = await rig.ActiveAsync(new PushAsk(Params()) { User = null });
        Assert.Empty(McpSecurityFixtures.Denials);

        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(
            PollRig.Orders, new McpToolSecurity(McpToolAccess.Authenticated), McpEventDelivery.Push));
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();

        await call.TerminatedAsync(PushRig.Revoked);
        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.event", Guid.Empty, PollRig.Orders),
            Assert.Single(McpSecurityFixtures.Denials));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116] [APIL-118] a denial audit that throws at a re-check is asked once: the "
                        + "stream is told it was revoked and ends, and the audit's exception is not caught")]
    public async Task A_throwing_audit_ends_the_stream()
    {
        var asked = 0;
        using var rig = new PushRig();
        Bind(rig, () =>
        {
            asked++;
            throw new InvalidOperationException("audit down");
        });
        var call = await TightenedAsync(rig);

        Assert.Equal(PushRig.Revoked, await call.NextAsync());
        await call.CompletedAsync();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(call.EndedAsync);

        Assert.Equal("audit down", failure.Message);
        Assert.Equal((1, 0, 0, 0), (asked, call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-118] a caller that leaves while the denial audit is running does not end "
                        + "the request under it: the request and its services last until the audit has returned")]
    public void A_slow_audit_is_awaited_through_a_disconnect() => OneThread.Run(async turns =>
    {
        var order = new List<string>();
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        using var rig = new PushRig();
        Bind(rig, async () =>
        {
            entered.SetResult();
            await release.Task;
            order.Add("audit returned");
        });
        var call = await TightenedAsync(rig);
        await entered.Task.WaitAsync(McpListenRig.Detector);
        var ended = call.Run.ContinueWith(
            _ => order.Add("request ended"), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        call.Lifetime.Disconnect();
        turns.Settle();
        release.SetResult();
        await call.EndedAsync();
        await ended;

        Assert.Equal(["audit returned", "request ended"], order);
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    });

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116] a denial audit that outlives the write limit does not hold the "
                        + "stream back: it is told it was revoked, and the request lasts until the audit has returned")]
    public async Task A_late_audit_does_not_hold_the_stream_back()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bounded = Task.CompletedTask;
        using var rig = new PushRig();
        Bind(rig, () =>
        {
            bounded = rig.Clock.NextBoundAsync();
            entered.SetResult();
            return release.Task;
        });
        var call = await TightenedAsync(rig);
        await entered.Task.WaitAsync(McpListenRig.Detector);
        await bounded.WaitAsync(McpListenRig.Detector);

        rig.Clock.Advance((int)PushClock.WriteLimit.TotalMilliseconds);

        Assert.Equal(PushRig.Revoked, await call.NextAsync());
        await call.CompletedAsync();
        Assert.Equal((false, 1), (call.Run.IsCompleted, rig.Streams.Count));

        release.SetResult();
        await call.EndedAsync();
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116] a revoked stream stays ended when telling it so fails: one write "
                        + "is tried, no error frame follows, and the request ends")]
    public async Task A_failed_terminal_write_does_not_bring_the_stream_back()
    {
        using var rig = new PushRig();
        Bind(rig, () => Task.CompletedTask);
        var call = await rig.ActiveAsync(new PushAsk(Params()) { User = null });
        var writes = 0;
        call.Sink.Gate = _ => ++writes == 1
            ? throw new InvalidOperationException("response completed")
            : Task.CompletedTask;

        await TightenAsync(rig);
        await call.EndedAsync();

        Assert.Equal((1, 0, 0, 0), (writes, call.Sink.Unread, rig.Streams.Count, rig.Budget.Taken));
    }

    // Provenance: APIL-116 PR 260 attack round 1 (reviewer-proposed, placed unchanged).
    [Fact]
    public void Terminal_write_failure_cannot_release_a_running_audit() =>
        OneThread.Run(async turns =>
        {
            using var rig = new PushRig();
            var entered = new TaskCompletionSource();
            var release = new TaskCompletionSource();
            var armed = Task.CompletedTask;

            Bind(rig, () =>
            {
                armed = rig.Clock.NextBoundAsync();
                entered.SetResult();
                return release.Task;
            });

            var call = await TightenedAsync(rig);
            await entered.Task.WaitAsync(McpListenRig.Detector);
            await armed.WaitAsync(McpListenRig.Detector);

            call.Sink.Gate = _ =>
                throw new InvalidOperationException("response completed");

            try
            {
                rig.Clock.Advance(
                    (int)PushClock.WriteLimit.TotalMilliseconds);
                turns.Settle();

                Assert.False(call.Run.IsCompleted);
                Assert.Equal(1, rig.Streams.Count);
            }
            finally
            {
                release.TrySetResult();
                turns.Settle();

                try
                {
                    await call.EndedAsync();
                }
                catch (InvalidOperationException ex)
                    when (ex.Message == "response completed")
                {
                }
            }
        });

    // Provenance: APIL-116 PR 260 attack round 2 (reviewer-proposed, placed unchanged).
    [Fact]
    public async Task Failed_terminal_write_cannot_swallow_an_independent_audit_cancellation()
    {
        using var rig = new PushRig();
        using var auditTimeout = new CancellationTokenSource();
        auditTimeout.Cancel();

        var asked = 0;
        Bind(rig, () =>
        {
            asked++;
            return Task.FromCanceled(auditTimeout.Token);
        });

        var call = await rig.ActiveAsync(
            new PushAsk(Params()) { User = null });

        var writes = 0;
        call.Sink.Gate = _ =>
        {
            writes++;
            throw new IOException("connection reset");
        };

        await TightenAsync(rig);

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            call.EndedAsync);

        Assert.Equal(auditTimeout.Token, failure.CancellationToken);
        Assert.Equal(1, asked);
        Assert.Equal(1, writes);
        Assert.Equal((0, 0), (rig.Streams.Count, rig.Budget.Taken));
    }

    private static void Bind(PushRig rig, Func<Task> record) =>
        rig.Poll.Services.GetRequiredService<McpBaseCatalogue>().Bind(
            new ApiLiteMcpHostRegistration("tests", "audit", _ => new AuditHost(record)));

    // A stream opened with no user id on a public type, which then comes to need one.
    private static async Task<PushCall> TightenedAsync(PushRig rig)
    {
        var call = await rig.ActiveAsync(new PushAsk(Params()) { User = null });
        await TightenAsync(rig);
        return call;
    }

    private static async Task TightenAsync(PushRig rig)
    {
        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(
            PollRig.Orders, new McpToolSecurity(McpToolAccess.Authenticated), McpEventDelivery.Push));
        await rig.PublishAsync("evt_1");
        await rig.TickAsync();
    }

    private sealed class AuditHost(Func<Task> record) : McpHost
    {
        protected override Task ApiLiteRefused(
            IServiceProvider services, Guid actor, string entityType, string attempted) => record();
    }

    // The test and the request take turns on one thread: a continuation is queued and run in order. So once Settle
    // returns, everything a disconnect set going has happened, and no clock is waited on to learn it.
    private sealed class OneThread : SynchronizationContext
    {
        private readonly Channel<(SendOrPostCallback Run, object? State)> posted =
            Channel.CreateUnbounded<(SendOrPostCallback, object?)>();

        public override void Post(SendOrPostCallback d, object? state) => posted.Writer.TryWrite((d, state));

        internal void Settle()
        {
            while (posted.Reader.TryRead(out var next)) next.Run(next.State);
        }

        internal static void Run(Func<OneThread, Task> test)
        {
            var held = Current;
            var turns = new OneThread();
            SetSynchronizationContext(turns);
            try
            {
                using var detector = new CancellationTokenSource(McpListenRig.Detector);
                var running = test(turns);
                _ = running.ContinueWith(
                    _ => turns.Post(static _ => { }, null), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                while (!running.IsCompleted)
                {
                    turns.posted.Reader.WaitToReadAsync(detector.Token).AsTask().GetAwaiter().GetResult();
                    turns.Settle();
                }

                running.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(held);
            }
        }
    }
}
