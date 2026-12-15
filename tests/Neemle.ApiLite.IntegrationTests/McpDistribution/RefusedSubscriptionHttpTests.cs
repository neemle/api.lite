using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class RefusedSubscriptionHttpTests
{
    private const string Acknowledged =
        "event: message\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/subscriptions/acknowledged\","
        + "\"params\":{\"_meta\":{\"io.modelcontextprotocol/subscriptionId\":1},\"notifications\":{}}}\n\n";

    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] over HTTP a signal that refuses the subscription: discover declares "
                        + "no listChanged, listen answers 200 with an empty acknowledgement and then only ends")]
    public async Task A_refused_subscription_answers_truthfully()
    {
        await using var host = await DistributedHost.StartAsync(
            services => services.AddSingleton<IMcpChangeSignal>(new UnreachableSignal()));

        var discover = await host.AnswerAsync("server/discover");
        using var response = await host.PostAsync(
            "subscriptions/listen", """{"notifications":{"toolsListChanged":true}}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var first = await DistributedHost.FrameAsync(reader);
        host.Tools.Add(DistributedHost.Tool());

        Assert.Contains("\"capabilities\":{\"tools\":{}}", discover, StringComparison.Ordinal);
        Assert.Equal(Acknowledged, first);
        Assert.StartsWith(DistributedHost.Completed(1), await host.EndAsync(reader), StringComparison.Ordinal);
    }
}
