// Provenance: APIL-235, FULL, round 3. The source below this line is the reviewer's, unchanged.
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UpstreamTimeoutReviewTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    [Fact]
    public void An_upstream_request_timeout_contains_callback_failures()
    {
        var logs = new PatLogCapture();
        using var services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(logs))
            .BuildServiceProvider();

        var upstreamTime = new ManualTimeProvider();
        using var disconnect = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(Deadline, upstreamTime);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(
            disconnect.Token, timeout.Token);

        var context = new DefaultHttpContext
        {
            RequestServices = services,
            RequestAborted = request.Token,
        };

        using var call = new CallToken(context, null, new ManualTimeProvider());
        var callbacks = 0;
        call.Token.Register(() => callbacks++);
        call.Token.Register(ThrowDuringCleanup);

        var escaped = Record.Exception(() => upstreamTime.Advance(Deadline));

        Assert.Null(escaped);
        Assert.True(call.CallerLeft);
        Assert.False(call.DeadlinePassed);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.Equal(1, callbacks);
        Assert.Contains("Application cleanup failed", logs.All);
    }

    [Fact]
    public async Task An_upstream_timeout_and_deadline_cancel_once_without_escaping()
    {
        var logs = new PatLogCapture();
        using var services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(logs))
            .BuildServiceProvider();

        var upstreamTime = new ManualTimeProvider();
        var protocolTime = new ManualTimeProvider();
        using var disconnect = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(Deadline, upstreamTime);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(
            disconnect.Token, timeout.Token);

        var context = new DefaultHttpContext
        {
            RequestServices = services,
            RequestAborted = request.Token,
        };

        using var call = new CallToken(context, Deadline, protocolTime);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var callbacks = 0;

        call.Token.Register(() =>
        {
            Interlocked.Increment(ref callbacks);
            entered.TrySetResult();

            if (!release.Wait(WaitLimit))
                throw new TimeoutException("Test synchronization timed out");

            ThrowDuringCleanup();
        });

        var upstream = Task.Run(() =>
            Record.Exception(() => upstreamTime.Advance(Deadline)));

        Exception? protocolFailure;
        try
        {
            await entered.Task.WaitAsync(WaitLimit);
            protocolFailure = Record.Exception(
                () => protocolTime.Advance(Deadline));
        }
        finally
        {
            release.Set();
        }

        var upstreamFailure = await upstream.WaitAsync(WaitLimit);

        Assert.Null(protocolFailure);
        Assert.Null(upstreamFailure);
        Assert.True(call.CallerLeft);
        Assert.True(call.DeadlinePassed);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.Equal(1, Volatile.Read(ref callbacks));
        Assert.Contains("Application cleanup failed", logs.All);
    }

    private static void ThrowDuringCleanup() =>
        throw new InvalidOperationException("Application cleanup failed");
}
