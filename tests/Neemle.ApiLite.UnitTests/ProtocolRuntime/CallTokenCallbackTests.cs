using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-235 QA finding 1: a cancellation callback that throws when the deadline passes left the timer's callback, which
// ends the process on a real timer.
[Trait("Layer", "Unit")]
public sealed class CallTokenCallbackTests : IDisposable
{
    private const string Secret = "what the callback knows";
    private const string Logged = "Neemle.ApiLite.Protocols A cancellation callback failed";
    private static readonly TimeSpan Deadline = TimeSpan.FromMilliseconds(50);

    private readonly PatLogCapture logs = new();
    private readonly ServiceProvider services;

    public CallTokenCallbackTests() =>
        services = new ServiceCollection().AddLogging(b => b.AddProvider(logs)).BuildServiceProvider();

    public void Dispose() => services.Dispose();

    [Fact(DisplayName = "[APIL-235 AC4] a callback that throws on the deadline is logged, not thrown out of the timer")]
    public void A_throwing_callback_is_logged()
    {
        var time = new ManualTimeProvider();
        using var call = new CallToken(Context(), Deadline, time);
        var others = 0;
        call.Token.Register(() => others++);
        call.Token.Register(Throw);

        time.Advance(Deadline);

        Assert.True(call.DeadlinePassed);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.Equal(1, others);
        Assert.Contains(Logged, logs.All);
        Assert.Contains(Secret, logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] on a real timer the process outlives a callback that throws on the deadline")]
    public async Task On_a_real_timer_the_process_outlives_a_throwing_callback()
    {
        // Long enough that both registrations are made before it passes, on a busy runner too.
        var call = new CallToken(Context(), TimeSpan.FromSeconds(2), TimeProvider.System);
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Callbacks run last registered first: this one runs after the throwing one.
        call.Token.Register(ran.SetResult);
        call.Token.Register(Throw);

        await ran.Task.WaitAsync(TimeSpan.FromSeconds(20));
        // Disposal waits for the deadline's callback to end, so the log is written when it returns.
        call.Dispose();

        Assert.Contains(Logged, logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] without logging a callback that throws on the deadline still stays inside")]
    public void Without_logging_a_throwing_callback_stays_inside()
    {
        var time = new ManualTimeProvider();
        using var call = new CallToken(new DefaultHttpContext(), Deadline, time);
        call.Token.Register(Throw);

        time.Advance(Deadline);

        Assert.True(call.Token.IsCancellationRequested);
        Assert.DoesNotContain(Logged, logs.All);
    }

    private static void Throw() => throw new InvalidOperationException(Secret);

    private DefaultHttpContext Context() => new() { RequestServices = services };
}
