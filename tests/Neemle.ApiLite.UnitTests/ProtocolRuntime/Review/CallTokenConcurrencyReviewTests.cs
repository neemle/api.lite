// Provenance: APIL-235, FULL, round 3. The source below the header is the reviewer's, unchanged except one type
// annotation the compiler required (Task<Exception?>? to Task<Exception>?, CS8619); no assertion changed.
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class CallTokenConcurrencyReviewTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Disposal_during_expiry_preserves_the_callback_and_restores_abort()
    {
        var logs = new PatLogCapture();
        using var services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(logs))
            .BuildServiceProvider();

        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            RequestAborted = abort.Token,
        };

        var time = new ManualTimeProvider();
        var call = new CallToken(context, Deadline, time);
        var token = call.Token;
        using var release = new ManualResetEventSlim();

        var entered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var disposing = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var completed = 0;

        token.Register(() =>
        {
            entered.TrySetResult();

            if (!release.Wait(WaitLimit))
                throw new TimeoutException("Test synchronization timed out");

            Interlocked.Increment(ref completed);
            throw new InvalidOperationException("Cleanup during disposal");
        });

        var firing = Task.Run(() =>
            Record.Exception(() => time.Advance(Deadline)));

        Task<Exception>? disposal = null;
        try
        {
            await entered.Task.WaitAsync(WaitLimit);

            disposal = Task.Run(() =>
            {
                disposing.TrySetResult();
                return Record.Exception(call.Dispose);
            });

            await disposing.Task.WaitAsync(WaitLimit);
        }
        finally
        {
            release.Set();
        }

        var timerFailure = await firing.WaitAsync(WaitLimit);
        var disposalFailure = await disposal!.WaitAsync(WaitLimit);

        Assert.Null(timerFailure);
        Assert.Null(disposalFailure);
        Assert.Equal(1, Volatile.Read(ref completed));
        Assert.True(token.IsCancellationRequested);
        Assert.Equal(abort.Token, context.RequestAborted);
        Assert.Contains("Cleanup during disposal", logs.All);
        Assert.Equal(0, time.Armed);
    }

    [Fact]
    public async Task Abort_during_deadline_callbacks_cancels_exactly_once()
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        var time = new ManualTimeProvider();
        using var call = new CallToken(context, Deadline, time);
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
        });

        var firing = Task.Run(() =>
            Record.Exception(() => time.Advance(Deadline)));

        Exception? abortFailure;
        try
        {
            await entered.Task.WaitAsync(WaitLimit);
            abortFailure = Record.Exception(abort.Cancel);
        }
        finally
        {
            release.Set();
        }

        var timerFailure = await firing.WaitAsync(WaitLimit);

        Assert.Null(timerFailure);
        Assert.Null(abortFailure);
        Assert.True(call.CallerLeft);
        Assert.True(call.DeadlinePassed);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.Equal(1, Volatile.Read(ref callbacks));
    }
}
