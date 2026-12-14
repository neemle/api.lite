using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Xunit;
using static Neemle.ApiLite.Tests.BodyEvent;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SseBodyTests
{
    [Theory(DisplayName = "[SEC][UC-041] [APIL-91 AC3] a stream is answered when a media range with a q over zero "
                      + "matches text/event-stream")]
    [InlineData("text/event-stream")]
    [InlineData("*/*")]
    [InlineData("text/*")]
    [InlineData("application/json, text/event-stream")]
    [InlineData("TEXT/EVENT-STREAM")]
    [InlineData("application/json", "text/event-stream")]
    [InlineData("text/event-stream;charset=utf-8")]
    [InlineData("text/event-stream;q=0.5")]
    [InlineData("text/event-stream;q=0.001")]
    [InlineData("text/event-stream;q=0.999")]
    [InlineData("text/event-stream;q=1")]
    [InlineData("text/event-stream;q=1.")]
    [InlineData("text/event-stream;q=1.0")]
    [InlineData("text/event-stream;q=1.000")]
    public async Task An_acceptable_request_is_answered_with_a_stream(params string[] accept)
    {
        var rig = new SseRig();

        await ExecuteAsync(rig, accept, writer => writer.WriteMessageAsync(SseRig.Json("1")));

        Assert.Equal(200, rig.Context.Response.StatusCode);
        Assert.Equal("text/event-stream", rig.Context.Response.ContentType);
        Assert.Equal("event: message\ndata: 1\n\n", rig.Text);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-91 AC3] a stream is refused 406, and nothing runs, when no media "
                      + "range with a q over zero matches text/event-stream")]
    [InlineData("text/event-stream;q=0")]
    [InlineData("text/event-stream;q=abc")]
    [InlineData("text/event-stream;Q=0")]
    [InlineData("text/event-stream;q=2")]
    [InlineData("text/event-stream;q=1.5")]
    [InlineData("text/event-stream;q=-1")]
    [InlineData("text/event-stream;q=")]
    [InlineData("text/event-stream;q")]
    [InlineData("text/event-stream;q=1abc")]
    [InlineData("text/event-stream;q=0.5abc")]
    [InlineData("text/event-stream;q=1x")]
    [InlineData("text/event-stream;q=0.5.5")]
    [InlineData("text/event-stream;q=1e5")]
    [InlineData("text/event-stream;q=10")]
    [InlineData("text/event-stream;q=01")]
    [InlineData("text/event-stream;q=.5")]
    [InlineData("text/event-stream;q=1 abc")]
    [InlineData("text/event-stream;q=\"1\"")]
    [InlineData("text/event-stream;q=0.")]
    [InlineData("text/event-stream;q=0.000")]
    [InlineData("text/event-stream;q=0.0001")]
    [InlineData("text/event-stream;q=1.0000")]
    [InlineData("text/event-stream;q=1.001")]
    [InlineData("text/event-stream;q=0, application/json")]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    [InlineData("nonsense")]
    [InlineData]
    public async Task An_unacceptable_request_is_refused_406(params string[] accept)
    {
        var rig = new SseRig();
        using var response = new MemoryStream();
        rig.Context.Response.Body = response;
        var ran = false;

        await ExecuteAsync(rig, accept, _ => Task.FromResult(ran = true));

        Assert.Equal(406, rig.Context.Response.StatusCode);
        Assert.Equal(
            "{\"error\":\"Accept must allow text/event-stream\"}", Encoding.UTF8.GetString(response.ToArray()));
        Assert.False(ran);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] while the stream runs the request's token is the stream's; after "
                      + "it the request has its own token back and the stream's is cancelled")]
    public async Task The_request_token_is_the_streams_while_it_runs()
    {
        var rig = new SseRig();
        McpSseWriter? seen = null;
        var during = CancellationToken.None;

        await Body(rig, writer =>
        {
            seen = writer;
            during = rig.Context.RequestAborted;
            Assert.False(during.IsCancellationRequested);
            return Task.CompletedTask;
        }).WriteAsync(rig.Context);

        Assert.Equal(seen!.Closed, during);
        Assert.Equal(rig.Abort.Token, rig.Context.RequestAborted);
        Assert.True(during.IsCancellationRequested);
        Assert.False(await seen.WriteMessageAsync(SseRig.Json("1")));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a write failure cancels the request token the work reads")]
    public async Task A_write_failure_cancels_the_request_token()
    {
        var rig = new SseRig();
        rig.Body.BeforeWrite = _ => throw new IOException("gone");
        var cancelled = false;

        await Body(rig, async writer =>
        {
            await writer.WriteMessageAsync(SseRig.Json("1"));
            cancelled = rig.Context.RequestAborted.IsCancellationRequested;
            rig.Context.RequestAborted.ThrowIfCancellationRequested();
        }).WriteAsync(rig.Context);

        Assert.True(cancelled);
        Assert.False(rig.Abort.IsCancellationRequested);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] an abort ends the work that waits on the token, without an error")]
    public async Task An_abort_ends_the_waiting_work()
    {
        var rig = new SseRig();

        var streaming = Body(rig, writer => Task.Delay(Timeout.Infinite, writer.Closed)).WriteAsync(rig.Context);
        await rig.Abort.CancelAsync();

        await streaming.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([Flush], rig.Events);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a request already aborted starts no work")]
    public async Task An_aborted_request_starts_no_work()
    {
        var rig = new SseRig();
        await rig.Abort.CancelAsync();
        var ran = false;

        await Body(rig, _ => Task.FromResult(ran = true)).WriteAsync(rig.Context);

        Assert.False(ran);
    }

    [Theory(DisplayName = "[APIL-91] a failure of the work, a cancellation of its own included, propagates and "
                      + "leaves the request its token")]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_failure_of_the_work_propagates(Type failure)
    {
        var rig = new SseRig();
        var thrown = (Exception)Activator.CreateInstance(failure)!;

        var seen = await Record.ExceptionAsync(() => Body(rig, _ => throw thrown).WriteAsync(rig.Context));

        Assert.Same(thrown, seen);
        Assert.Equal(rig.Abort.Token, rig.Context.RequestAborted);
        rig.Time.Advance(SseRig.Interval);
        Assert.Equal("", rig.Text);
    }

    private static McpSseBody Body(SseRig rig, Func<McpSseWriter, Task> produce) => new(rig.Options, produce);

    private static Task ExecuteAsync(SseRig rig, string[] accept, Func<McpSseWriter, Task> produce)
    {
        if (accept.Length > 0) rig.Context.Request.Headers.Accept = new StringValues(accept);
        return McpSseBody.Result(rig.Context, produce).ExecuteAsync(Loggable(rig.Context));
    }

    private static HttpContext Loggable(DefaultHttpContext context)
    {
        var services = new ServiceCollection().AddLogging()
            .AddSingleton(context.RequestServices.GetRequiredService<ApiLiteOptions>());
        context.RequestServices = services.BuildServiceProvider();
        return context;
    }
}
