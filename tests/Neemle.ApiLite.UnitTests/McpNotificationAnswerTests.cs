using System.IO;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-27 FULL round 1 (A04): a notification has no answer of its own, so the library says 202 only when nothing else
// has answered the HTTP response.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpNotificationAnswerTests
{
    private const string Notification = """
        {"jsonrpc":"2.0","method":"tools/call","params":{"name":"x","arguments":{}}}
        """;

    private static async Task<DefaultHttpContext> Served(int? status, string answered)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(Notification));
        ctx.Response.Body = new MemoryStream();

        var result = await McpJsonRpc.ServeAsync(ctx, (_, _, _) =>
        {
            if (status is { } code) ctx.Response.StatusCode = code;
            return Task.FromResult(answered);
        });
        await result.ExecuteAsync(ctx);
        return ctx;
    }

    [Fact(DisplayName = "[APIL-27][A04] a notification nobody answered is accepted with 202")]
    public async Task A_notification_nobody_answered_is_accepted()
    {
        var ctx = await Served(null, "");

        Assert.Equal(StatusCodes.Status202Accepted, ctx.Response.StatusCode);
    }

    [Fact(DisplayName = "[APIL-27][A04] a notification the admission stage refused without writing is accepted "
        + "with 202 (a notification gets no tool error)")]
    public async Task A_notification_refused_silently_is_accepted()
    {
        var ctx = await Served(null, "{\"error\":true}");

        Assert.Equal(StatusCodes.Status202Accepted, ctx.Response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][APIL-27][A04] a notification keeps the status the admission stage answered with")]
    [InlineData(StatusCodes.Status204NoContent)]
    [InlineData(StatusCodes.Status401Unauthorized)]
    [InlineData(StatusCodes.Status403Forbidden)]
    [InlineData(StatusCodes.Status429TooManyRequests)]
    [InlineData(StatusCodes.Status503ServiceUnavailable)]
    public async Task A_notification_keeps_the_stage_answer(int status)
    {
        var ctx = await Served(status, "");

        Assert.Equal(status, ctx.Response.StatusCode);
    }
}
