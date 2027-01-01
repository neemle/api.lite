using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class CallTokenTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [Fact(DisplayName = "[APIL-235 AC3] an action and a check that reads ctx.RequestAborted see the same token")]
    public void The_action_and_the_context_see_one_token()
    {
        var context = new DefaultHttpContext();
        var accessor = new HttpContextAccessor { HttpContext = context };

        using var call = new CallToken(context, Deadline, new ManualTimeProvider());

        Assert.Equal(call.Token, context.RequestAborted);
        Assert.Equal(call.Token, accessor.HttpContext!.RequestAborted);
        Assert.True(call.Token.CanBeCanceled);
        Assert.False(call.Token.IsCancellationRequested);
    }

    [Fact(DisplayName = "[APIL-235 AC3] the token fires when the caller leaves")]
    public void The_token_fires_on_abort()
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        using var call = new CallToken(context, Deadline, new ManualTimeProvider());

        abort.Cancel();

        Assert.True(call.Token.IsCancellationRequested);
        Assert.True(context.RequestAborted.IsCancellationRequested);
        Assert.True(call.CallerLeft);
        Assert.False(call.DeadlinePassed);
    }

    [Fact(DisplayName = "[APIL-235 AC3] the token fires on the deadline")]
    public void The_token_fires_on_the_deadline()
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        var time = new ManualTimeProvider();
        using var call = new CallToken(context, Deadline, time);

        time.Advance(Deadline - TimeSpan.FromTicks(1));
        var before = call.Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromTicks(1));

        Assert.False(before);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.True(context.RequestAborted.IsCancellationRequested);
        Assert.True(call.DeadlinePassed);
        Assert.False(call.CallerLeft);
    }

    [Fact(DisplayName = "[APIL-235 AC3] the longest timeout a timer holds is a deadline")]
    public void The_longest_timeout_is_a_deadline()
    {
        var longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        var time = new ManualTimeProvider();
        using var call = new CallToken(new DefaultHttpContext(), longest, time);

        time.Advance(longest);

        Assert.True(call.DeadlinePassed);
    }

    [Theory(DisplayName = "[APIL-235 AC3] no timeout, or one longer than a timer holds, is no deadline")]
    [InlineData(null)]
    [InlineData((long)uint.MaxValue)]
    [InlineData(99_999_999L * 3_600_000)]
    public void No_deadline(long? milliseconds)
    {
        TimeSpan? timeout = milliseconds is { } value ? TimeSpan.FromMilliseconds(value) : null;
        var time = new ManualTimeProvider();
        using var call = new CallToken(new DefaultHttpContext(), timeout, time);

        time.Advance(TimeSpan.FromDays(3650));

        Assert.False(call.Token.IsCancellationRequested);
        Assert.False(call.DeadlinePassed);
    }

    [Fact(DisplayName = "[APIL-235 AC3] after the call the context has the request's own token again")]
    public void Disposal_puts_the_requests_token_back()
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        var time = new ManualTimeProvider();
        var call = new CallToken(context, Deadline, time);
        var token = call.Token;

        call.Dispose();
        var armed = time.Armed;
        time.Advance(Deadline);
        var restored = context.RequestAborted;
        abort.Cancel();

        Assert.Equal(abort.Token, restored);
        Assert.Equal(0, armed);
        Assert.False(token.IsCancellationRequested);
    }
}
