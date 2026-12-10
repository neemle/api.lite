using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-146 comment 88ca0152 item 3: the upper bound of Auth.ProviderTimeout is a start-up refusal, because the timer
// the chain starts per provider call accepts at most uint.MaxValue - 1 milliseconds and a request-time throw would be
// an authentication failure path.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainTimeoutBoundTests
{
    private static readonly TimeSpan Max = TimeSpan.FromMilliseconds(4294967294);
    private static readonly TimeSpan Millisecond = TimeSpan.FromMilliseconds(1);

    [Fact(DisplayName = "[UC-029] [APIL-146] the largest ProviderTimeout, uint.MaxValue - 1 milliseconds, starts")]
    public void The_maximum_is_accepted()
    {
        var auth = new ApiLiteAuthOptions { ProviderTimeout = Max };

        Assert.Empty(AuthStartup.Refusals(auth, [], []));
        Assert.Equal(Max, AuthStartup.MaxProviderTimeout);
    }

    [Theory(DisplayName = "[UC-029] [APIL-146] a ProviderTimeout above the maximum refuses start-up naming the option and the maximum")]
    [InlineData(1)]
    [InlineData(1000)]
    public void Above_the_maximum_is_refused(int extraMilliseconds)
    {
        var timeout = Max + Millisecond * extraMilliseconds;
        var auth = new ApiLiteAuthOptions { ProviderTimeout = timeout };

        var refusals = AuthStartup.Refusals(auth, [], []);

        Assert.Equal([$"Auth.ProviderTimeout must be at most {Max}; it is {timeout}."], refusals);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146] MapApiLite refuses a ProviderTimeout above the maximum with the other provider refusals in one message, and maps no route")]
    public void The_refusal_joins_the_others()
    {
        var module = new ApiLiteModule("ChainBound", _ => { }, "\"/p\":{}", "\"S\":{}", Protected("ChainController.Secret"));
        Isolated(() =>
        {
            ApiLiteRegistry.Register(module);
            var routes = Build(o =>
            {
                o.Auth.ProviderTimeout = Max + Millisecond;
                o.Auth.Rest.None();
            });

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains($"- Auth.ProviderTimeout must be at most {Max}; it is {Max + Millisecond}.", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("- Auth.Rest has no provider but 1 protected actions need a caller: ChainController.Secret.", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] a request at the largest ProviderTimeout runs through the timer without throwing, and times out one tick short of nothing: pending at the bound minus a tick, 401 at the bound", Timeout = 20000)]
    public async Task A_request_runs_at_the_maximum()
    {
        var time = new ManualTimeProvider();
        var served = ChainHost.Start(o =>
        {
            o.Auth.ProviderTimeout = Max;
            o.Auth.Rest.Use(new FakeAuthenticationProvider("a", FakeAuthStep.Authenticated(ChainHost.Principal())));
        }, time, mcp: false);
        var held = ChainHost.Start(o =>
        {
            o.Auth.ProviderTimeout = Max;
            o.Auth.Rest.Use(ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>()));
        }, time, mcp: false);

        var reply = await served.Send(ChainHost.ProtectedPath);
        var (request, context) = await held.Begin(ChainHost.ProtectedPath);
        time.Advance(Max - TimeSpan.FromTicks(1));
        Assert.False(await Settle.Becomes(() => request.IsCompleted));
        time.Advance(TimeSpan.FromTicks(1));
        await request;

        Assert.Equal(200, reply.Status);
        Assert.Equal(401, context.Response.StatusCode);
    }
}
