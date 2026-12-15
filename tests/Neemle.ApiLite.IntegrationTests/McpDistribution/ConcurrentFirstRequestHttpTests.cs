using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ConcurrentFirstRequestHttpTests
{
    private const int Hosts = 10;

    private const int Requests = 8;

    private const string Honoured = "\"notifications\":{\"toolsListChanged\":true}";

    private static Task<DistributedHost> DefaultAsync() => DistributedHost.StartAsync(_ => { }, TimeProvider.System);

    private static Task<string[]> TogetherAsync(Func<Task<string>> request) =>
        Task.WhenAll(Enumerable.Range(0, Requests).Select(_ => request()));

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC3] over HTTP the concurrent first listens of a default host are all "
                        + "acknowledged with toolsListChanged")]
    public async Task Concurrent_first_listens_are_honoured()
    {
        for (var i = 0; i < Hosts; i++)
        {
            await using var host = await DefaultAsync();

            var acknowledged = await TogetherAsync(
                async () => await DistributedHost.FrameAsync(await host.ListenAsync()));

            Assert.All(acknowledged, x => Assert.Contains(Honoured, x, StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100 AC3] over HTTP the concurrent first discovers of a default host all "
                        + "declare listChanged")]
    public async Task Concurrent_first_discovers_declare()
    {
        for (var i = 0; i < Hosts; i++)
        {
            await using var host = await DefaultAsync();

            var answers = await TogetherAsync(() => host.AnswerAsync("server/discover"));

            Assert.All(answers, x => Assert.Contains("\"listChanged\":true", x, StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] over HTTP a listen on a subscription that does not return is "
                        + "answered 200 and, when the server stops, acknowledged empty and completed")]
    public async Task A_listen_on_a_blocked_subscribe_ends_with_the_server()
    {
        var signal = new BlockedSignal();
        await using var host = await DistributedHost.StartAsync(
            services => services.AddSingleton<IMcpChangeSignal>(signal), TimeProvider.System);
        try
        {
            using var reader = await host.ListenAsync();

            var rest = await host.EndAsync(reader);

            Assert.Contains("\"notifications\":{}", rest, StringComparison.Ordinal);
            Assert.Contains(DistributedHost.Completed(1), rest, StringComparison.Ordinal);
        }
        finally
        {
            signal.Release.Set();
        }
    }
}
