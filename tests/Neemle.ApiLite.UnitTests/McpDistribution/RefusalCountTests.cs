using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class RefusalCountTests
{
    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] each refused subscription is counted, and an accepted one is not")]
    public async Task Refusals_are_counted()
    {
        var signal = new RegisteringThenThrowingSignal();
        using var rig = new SubscribeRig(signal);
        var status = rig.Services.GetRequiredService<McpSignalStatus>();

        await rig.DiscoverAsync();
        await rig.DiscoverAsync();
        await rig.DiscoverAsync();
        Assert.Equal(2, status.FailedCount);

        signal.Refusing = false;
        rig.Time.Advance(TimeSpan.FromSeconds(1));
        await rig.DiscoverAsync();

        Assert.Equal(3, signal.Handlers.Count);
        Assert.Equal(2, status.FailedCount);
    }

    [Fact(DisplayName = "[UC-044] [APIL-100] a listen registry with no change signal has nothing to subscribe to")]
    public async Task Without_a_signal_there_is_nothing_to_ask()
    {
        using var registry = new McpListenRegistry();

        var outcome = await registry.AskAsync();

        Assert.True(outcome.IsCompleted);
        Assert.True(await outcome);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the status carries the count and nothing else")]
    public void The_public_members_are_the_expected_set()
    {
        Assert.Equal(["get_FailedCount", "FailedCount"], typeof(McpSignalStatus)
            .GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(x => x.Name));
    }
}
