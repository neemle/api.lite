using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpListenRepeatedMemberTests
{
    [Theory(DisplayName = "[SEC][UC-044] [APIL-111] a listen request that sends a params member it reads twice is "
                          + "-32602 with HTTP 400 naming it, with no slot taken")]
    [InlineData("{},\"params\":{}", "params")]
    [InlineData("{\"notifications\":{},\"notifications\":{\"toolsListChanged\":true}}", "notifications")]
    [InlineData("{\"notifications\":{\"toolsListChanged\":true,\"toolsListChanged\":false}}", "toolsListChanged")]
    [InlineData("{\"notifications\":{\"eventsListChanged\":true,\"eventsListChanged\":false}}", "eventsListChanged")]
    public async Task A_member_sent_twice(string parameters, string member)
    {
        var rig = new McpListenRig();

        var call = await rig.StartAsync(parameters);

        GoldenJson.AssertByteExact(PollWire.Failure(-32602, "Invalid params: " + member), await call.Sink.NextAsync());
        Assert.Equal(StatusCodes.Status400BadRequest, call.Context.Response.StatusCode);
        await call.EndedAsync();
        Assert.Equal(0, rig.Budget.Taken);
    }
}
