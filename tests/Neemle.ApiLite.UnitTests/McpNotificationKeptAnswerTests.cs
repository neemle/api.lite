using System.IO;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-27 QA F1 (rows derived from QA's probe A_notification_whose_stage_answered_with_200_keeps_that_answer). A
// notification is accepted with 202 only when nothing answered the HTTP response (AdmissionRefusal.Unanswered: not
// started, status 200, no Content-Length, no body written). McpNotificationAnswerTests pins the status leg; these
// rows pin the other three, each of which must leave the stage's own answer as the stage made it even when the status
// is still the default 200.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpNotificationKeptAnswerTests
{
    private const string Notification = """
        {"jsonrpc":"2.0","method":"tools/call","params":{"name":"x","arguments":{}}}
        """;

    private const string StageBody = "answered by the stage";

    private sealed class StartedResponse : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private static async Task<(IResult Result, DefaultHttpContext Ctx)> Served(Func<HttpContext, Task> stage)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(Notification));
        ctx.Response.Body = new MemoryStream();

        var result = await McpJsonRpc.ServeAsync(ctx, async (_, _, _) =>
        {
            await stage(ctx);
            return "";
        });
        await result.ExecuteAsync(ctx);
        return (result, ctx);
    }

    private static string BodyOf(HttpContext ctx) =>
        Encoding.UTF8.GetString(((MemoryStream)ctx.Response.Body).ToArray());

    [Fact(DisplayName = "[SEC][APIL-27][F1] a notification whose stage wrote a body at status 200 keeps that answer")]
    public async Task A_stage_body_at_200_is_kept()
    {
        var (result, ctx) = await Served(c => c.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(StageBody)).AsTask());

        Assert.IsNotType<StatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status200OK, ctx.Response.StatusCode);
        Assert.Equal(StageBody, BodyOf(ctx));
    }

    [Fact(DisplayName = "[SEC][APIL-27][F1] a notification whose stage set a Content-Length at status 200 keeps it")]
    public async Task A_stage_content_length_at_200_is_kept()
    {
        var (result, ctx) = await Served(c =>
        {
            c.Response.ContentLength = 3;
            return Task.CompletedTask;
        });

        Assert.IsNotType<StatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status200OK, ctx.Response.StatusCode);
        Assert.Equal(3, ctx.Response.ContentLength);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F1] a notification whose stage left the response started is not overwritten")]
    public async Task A_started_response_is_not_overwritten()
    {
        var (result, ctx) = await Served(c =>
        {
            c.Features.Set<IHttpResponseFeature>(new StartedResponse());
            return Task.CompletedTask;
        });

        Assert.IsNotType<StatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status200OK, ctx.Response.StatusCode);
    }
}
