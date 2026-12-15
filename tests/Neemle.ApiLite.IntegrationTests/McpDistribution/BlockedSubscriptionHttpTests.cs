using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class BlockedSubscriptionHttpTests
{
    private const string NotDeclared = "\"capabilities\":{\"tools\":{}}";

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] over HTTP a subscription that does not return holds no discover: "
                        + "a later one answers while the first still waits, and the first answers when its wait ends")]
    public async Task A_blocked_subscribe_answers_discover()
    {
        var signal = new BlockedSignal();
        var time = new ManualTimeProvider();
        await using var host = await DistributedHost.StartAsync(
            services => services.AddSingleton<IMcpChangeSignal>(signal), time);
        try
        {
            var first = host.AnswerAsync("server/discover");
            Assert.True(signal.Entered.Wait(DistributedHost.Detector));

            Assert.Contains(NotDeclared, await host.AnswerAsync("server/discover"), StringComparison.Ordinal);
            Assert.False(first.IsCompleted);
            using var detector = new CancellationTokenSource(DistributedHost.Detector);
            while (!first.IsCompleted)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(1, detector.Token);
            }

            Assert.Contains(NotDeclared, await first, StringComparison.Ordinal);
        }
        finally
        {
            signal.Release.Set();
        }
    }
}
