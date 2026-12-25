using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatOverrunTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private static ScriptedProvider Answering(string name, AuthResult answer, Action? first = null) => new(name, _ =>
    {
        first?.Invoke();
        return Task.FromResult<AuthResult?>(answer);
    });

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] an Anonymous or Challenge answer that overran the bound is "
        + "Failed and the next provider is not called")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_late_answer_without_a_principal_is_failed(bool challenge, bool timerFires)
    {
        var time = new SplitTimeProvider();
        var answer = challenge ? AuthResult.Challenge(new AuthChallenge("Bearer")) : AuthResult.Anonymous();
        Action overrun = timerFires ? time.FireTimers : () => time.PassTimestamp(Bound + Tick);
        var next = Answering("next", AuthResult.Authenticated(ChainHost.Principal()));

        var outcome = await ProviderWalk.RunAsync(
            Context(), [Answering("late", answer, overrun), next], Bound, time);

        Assert.Equal(ChainVerdict.Failed, outcome.Verdict);
        Assert.Equal(0, next.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] with the timer callback not yet run, the elapsed time alone "
        + "refuses a result returned at or past the bound")]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task The_elapsed_time_bounds_a_result_the_timer_missed(long ticksPastBound, bool served)
    {
        var time = new SplitTimeProvider();
        var lookups = PatLookups.Returning(token =>
        {
            time.PassTimestamp(Bound + TimeSpan.FromTicks(ticksPastBound));
            return PatLookups.Identity(token);
        });
        var context = Context(time);
        Authorize(Sentinel)(context);

        var outcome = await ProviderWalk.RunAsync(context, [Provider(lookups)], Bound, time);

        Assert.Equal(served ? ChainVerdict.Authenticated : ChainVerdict.Failed, outcome.Verdict);
    }
}
