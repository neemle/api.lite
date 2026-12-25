using Xunit;
using static Neemle.ApiLite.Tests.PatKit;
namespace Neemle.ApiLite.Tests;
[Trait("Layer", "Unit")]
public sealed class PatAttackReviewTests
{
    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a synchronous lookup that outlives the bound is Failed")]
    public async Task Synchronous_lookup_that_outlives_the_bound_is_failed()
    {
        var time = new ManualTimeProvider();
        var bound = TimeSpan.FromSeconds(30);
        var lookups = PatLookups.Returning(token =>
        {
            time.Advance(bound + TimeSpan.FromTicks(1));
            return PatLookups.Identity(token);
        });
        var context = Bearer(Sentinel);

        var outcome = await ProviderWalk.RunAsync(
            context, [Provider(lookups)], bound, time);

        Assert.Equal(ChainVerdict.Failed, outcome.Verdict);
    }
}
