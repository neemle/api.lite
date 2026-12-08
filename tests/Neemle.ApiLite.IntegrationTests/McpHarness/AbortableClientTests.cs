using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class AbortableClientTests
{
    private static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    [Fact(DisplayName = "[APIL-172] a handler awaiting RequestAborted completes after AbortAsync on the handle")]
    public async Task AbortAsync_releases_a_handler_awaiting_request_aborted()
    {
        var entered = NewSignal();
        var released = NewSignal();
        await using var host = await LoopbackMcpHost.StartAsync(
            app => app.MapGet("/hold", (HttpContext context) => Hold(context, entered, released)));
        using var detector = new CancellationTokenSource(Detector);
        using var request = Start(host, "/hold");

        await entered.Task.WaitAsync(detector.Token);
        Assert.False(released.Task.IsCompleted);
        await request.AbortAsync();
        await released.Task.WaitAsync(detector.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => request.Response);
    }

    [Fact(DisplayName = "[APIL-172] AbortAsync after the response headers closes the connection under an open stream")]
    public async Task AbortAsync_closes_a_connection_under_an_open_stream()
    {
        var entered = NewSignal();
        var released = NewSignal();
        await using var host = await LoopbackMcpHost.StartAsync(
            app => app.MapGet("/stream", (HttpContext context) => Stream(context, entered, released)));
        using var detector = new CancellationTokenSource(Detector);
        using var request = Start(host, "/stream");

        using var response = await request.Response.WaitAsync(detector.Token);
        await entered.Task.WaitAsync(detector.Token);
        await request.AbortAsync();
        await released.Task.WaitAsync(detector.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact(DisplayName = "[APIL-172] AbortAsync on a request whose connection failed throws the connect failure")]
    public async Task AbortAsync_reports_a_failed_connection()
    {
        var host = await LoopbackMcpHost.StartAsync(_ => { });
        var closed = host.BaseAddress;
        await host.DisposeAsync();
        using var request = new AbortableClient(closed).Start(new HttpRequestMessage(HttpMethod.Get, "/"));

        await Assert.ThrowsAsync<SocketException>(() => request.AbortAsync());
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => request.Response);
    }

    private static AbortableRequest Start(LoopbackMcpHost host, string path) =>
        new AbortableClient(host.BaseAddress).Start(new HttpRequestMessage(HttpMethod.Get, path));

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task Hold(HttpContext context, TaskCompletionSource entered, TaskCompletionSource released)
    {
        entered.TrySetResult();
        await Released(context, released);
    }

    private static async Task Stream(HttpContext context, TaskCompletionSource entered, TaskCompletionSource released)
    {
        await context.Response.WriteAsync("first");
        entered.TrySetResult();
        await Released(context, released);
    }

    private static async Task Released(HttpContext context, TaskCompletionSource released)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            released.TrySetResult();
        }
    }
}
