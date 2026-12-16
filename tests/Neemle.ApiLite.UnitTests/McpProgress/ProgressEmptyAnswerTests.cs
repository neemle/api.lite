using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressEmptyAnswerTests
{
    [Fact(DisplayName = "[APIL-106 D4] an empty answer means an admission stage already answered: the modern path "
                        + "writes nothing over the status and the body the stage wrote")]
    public async Task An_empty_answer_leaves_the_stage_response_alone()
    {
        var body = new MemoryStream();
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = body;
        context.Response.StatusCode = StatusCodes.Status418ImATeapot;
        await context.Response.WriteAsync("stage");

        await McpModernToolsCall.Result("").ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status418ImATeapot, context.Response.StatusCode);
        Assert.Equal("stage", Encoding.UTF8.GetString(body.ToArray()));
    }

    [Theory(DisplayName = "[APIL-106 D4] over the real host a stage that answered the response itself keeps its "
                          + "status and body, with or without a progress token")]
    [InlineData(null)]
    [InlineData("\"tok\"")]
    public async Task A_stage_answer_is_the_whole_response(string? token)
    {
        await using var rig = await ProgressRig.StartAsync(extra: services =>
            services.AddSingleton<IAdmissionStage>(new ProgressStage(_ => { }, Teapot)));
        rig.Add("rt.work", ProgressHandlers.Silent());

        var reply = await rig.SendAsync(ProgressRig.Call("rt.work", token));

        Assert.Equal(StatusCodes.Status418ImATeapot, reply.Status);
        Assert.Equal("stage", reply.Body);
    }

    private static Task Teapot(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status418ImATeapot;
        return context.Response.WriteAsync("stage");
    }
}
