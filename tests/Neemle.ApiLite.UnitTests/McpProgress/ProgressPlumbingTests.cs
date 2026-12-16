using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressPlumbingTests
{
    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC6] the sink of a request is found only through that request's own "
                        + "context, and a call with no request, no context or no sink has the inert one")]
    public void The_sink_is_found_through_the_request_context()
    {
        var rig = new ProgressSinkRig();
        var other = new DefaultHttpContext();

        Assert.Same(rig.Sink, McpProgressSink.For(Services(rig.Context)));
        Assert.Same(McpProgressNone.Instance, McpProgressSink.For(Services(other)));
        Assert.Same(McpProgressNone.Instance, McpProgressSink.For(Services(null)));
        Assert.Same(McpProgressNone.Instance, McpProgressSink.For(new ServiceCollection().BuildServiceProvider()));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC6] something else under the sink's key is no sink")]
    public void Something_else_under_the_key_is_ignored()
    {
        var context = new DefaultHttpContext();
        context.Items[McpProgressSink.ItemKey] = "not a sink";

        Assert.Same(McpProgressNone.Instance, McpProgressSink.For(Services(context)));
    }

    [Fact(DisplayName = "[APIL-106 AC5] disposing the stream gives the request its own abort token back and removes "
                        + "the sink from the context")]
    public async Task Disposal_restores_the_request()
    {
        var original = new CancellationTokenSource();
        var rig = new ProgressSinkRig(aborted: original.Token);
        Assert.NotEqual(original.Token, rig.Context.RequestAborted);

        await rig.Sink.DisposeAsync();

        Assert.Equal(original.Token, rig.Context.RequestAborted);
        Assert.False(rig.Context.Items.ContainsKey(McpProgressSink.ItemKey));
        Assert.True(rig.Sink.ReportAsync(1).IsCompletedSuccessfully);
        Assert.Empty(rig.Frames);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC5] the token the handler is given is cancelled when the client "
                        + "goes, and when the stream is disposed")]
    public async Task The_handler_token_follows_the_client()
    {
        using var client = new CancellationTokenSource();
        var rig = new ProgressSinkRig(aborted: client.Token);
        var handlerToken = rig.Context.RequestAborted;

        Assert.False(handlerToken.IsCancellationRequested);
        await client.CancelAsync();

        Assert.True(handlerToken.IsCancellationRequested);
        await rig.Sink.DisposeAsync();
    }

    [Fact(DisplayName = "[APIL-106 AC2] the inert sink accepts every report and McpToolInvocation carries it by "
                        + "default, also through 'with'")]
    public async Task The_inert_sink_is_the_default()
    {
        var call = new McpToolInvocation("n", new ServiceCollection().BuildServiceProvider(), new McpCaller(null), "1",
            default);

        await call.Progress.ReportAsync(1, 2, "x");

        Assert.Same(McpProgressNone.Instance, call.Progress);
        Assert.Same(McpProgressNone.Instance, (call with { RpcId = "2" }).Progress);
    }

    private static IServiceProvider Services(HttpContext? context) =>
        new ServiceCollection().AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context })
            .BuildServiceProvider();
}
