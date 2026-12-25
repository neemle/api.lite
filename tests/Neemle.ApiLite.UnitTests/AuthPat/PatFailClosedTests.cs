using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatFailClosedTests
{
    private const string Token = "tok-1";

    private static Exception Make(string kind) => kind switch
    {
        "exception" => new Exception(Sentinel),
        "invalid-operation" => new InvalidOperationException(Sentinel),
        "null-reference" => new NullReferenceException(Sentinel),
        "argument" => new ArgumentException(Sentinel),
        "argument-null" => new ArgumentNullException(Sentinel),
        "timeout-cancel" => new OperationCanceledException(Sentinel),
        _ => new TaskCanceledException(Sentinel),
    };

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate that throws is Failed, never Anonymous, and "
        + "nothing of the exception is in the result")]
    [InlineData("exception")]
    [InlineData("invalid-operation")]
    [InlineData("null-reference")]
    [InlineData("argument")]
    [InlineData("argument-null")]
    [InlineData("timeout-cancel")]
    [InlineData("task-cancel")]
    public async Task A_throwing_delegate_is_failed(string kind)
    {
        var result = await Bearing(PatLookups.Throwing(_ => Make(kind)), Token);

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Null(result.Principal);
        Assert.Null(result.ChallengeToSend);
        Assert.DoesNotContain(Sentinel, result.ToString(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate whose task faults is Failed, never Anonymous")]
    [InlineData("exception")]
    [InlineData("invalid-operation")]
    [InlineData("null-reference")]
    [InlineData("argument")]
    [InlineData("timeout-cancel")]
    [InlineData("task-cancel")]
    public async Task A_faulting_delegate_is_failed(string kind)
    {
        var result = await Bearing(PatLookups.Faulting(_ => Make(kind)), Token);

        Assert.Equal(AuthResultKind.Failed, result.Kind);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] an unknown token (the delegate answers nothing) is Failed, "
        + "never Anonymous")]
    public async Task An_unknown_token_is_failed()
    {
        var lookups = PatLookups.Unknown();

        var result = await Bearing(lookups, Token);

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal([Token], lookups.Tokens);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate cut off by the request being aborted is not turned "
        + "into an answer: the cancellation is rethrown")]
    public async Task A_request_abort_is_rethrown()
    {
        using var aborted = new CancellationTokenSource();
        var context = Bearer(Token);
        context.RequestAborted = aborted.Token;
        var pending = Provider(PatLookups.Honouring()).AuthenticateAsync(context, aborted.Token);

        await aborted.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate cut off by a token that is not the request's (the "
        + "chain's bound) is Failed")]
    public async Task A_bound_cancel_is_failed()
    {
        using var bound = new CancellationTokenSource();
        var pending = Provider(PatLookups.Honouring()).AuthenticateAsync(Bearer(Token), bound.Token);

        await bound.CancelAsync();

        Assert.Equal(AuthResultKind.Failed, (await pending).Kind);
    }
}
