using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatChainTimeoutTests
{
    private const string Token = "tok-1";
    private const string McpBody = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private static ChainHost Start(PatLookups lookups, ManualTimeProvider time) => ChainHost.Start(options =>
    {
        options.Auth.ProviderTimeout = Bound;
        options.Auth.Rest.Use(PatKit.Provider(lookups));
        options.Auth.Mcp.Use(PatKit.Provider(lookups));
    }, time);

    private static Task<(Task Request, HttpContext Context)> Begin(ChainHost host, bool mcp) => mcp
        ? host.Begin("/mcp", "POST", "application/json", McpBody, Authorize(Token))
        : host.Begin(ChainHost.ProtectedPath, prepare: Authorize(Token));

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate that outlives ProviderTimeout is still waited for "
        + "at the bound minus one tick and is a 401 at the bound plus one tick, on REST and on MCP", Timeout = 30000)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_late_delegate_is_a_401(bool mcp, bool honouring)
    {
        var late = new TaskCompletionSource<PatIdentity?>();
        var lookups = honouring ? PatLookups.Honouring() : PatLookups.Pending(late);
        var time = new ManualTimeProvider();
        var (request, context) = await Begin(Start(lookups, time), mcp);
        await Settle.Until(() => lookups.Calls == 1);

        time.Advance(Bound - Tick);
        var early = await Settle.Becomes(() => request.IsCompleted);
        time.Advance(Tick + Tick);
        await request;
        late.TrySetResult(PatLookups.Identity(Token));

        Assert.False(early);
        Assert.Equal(401, context.Response.StatusCode);
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] a delegate that answers before the bound authenticates the "
        + "request: the bound is not a refusal in itself", Timeout = 30000)]
    public async Task A_timely_delegate_is_served()
    {
        var time = new ManualTimeProvider();
        var host = Start(PatLookups.Only(Token), time);

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Token));

        Assert.Equal(200, reply.Status);
        Assert.Equal("ran:" + Subject, reply.Body);
    }
}
