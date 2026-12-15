using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class BlockedSubscriptionHttpTests
{
    private const string NotDeclared = "\"capabilities\":{\"tools\":{}}";

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] over HTTP a subscription that does not return holds no discover: "
                        + "those arriving during the wait end with it, and a later one answers at once")]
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
            var second = host.AnswerAsync("server/discover");
            using var detector = new CancellationTokenSource(DistributedHost.Detector);
            while (!first.IsCompleted || !second.IsCompleted)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(1, detector.Token);
            }

            var later = await host.AnswerAsync("server/discover");

            foreach (var answer in new[] { await first, await second, later })
                Assert.Contains(NotDeclared, answer, StringComparison.Ordinal);
        }
        finally
        {
            signal.Release.Set();
        }
    }
}
