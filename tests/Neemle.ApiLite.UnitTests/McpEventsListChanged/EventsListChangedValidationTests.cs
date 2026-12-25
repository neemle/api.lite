using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// 803 provenance: APIL-167, pass FULL, round 1.
[Trait("Layer", "Unit")]
public sealed class EventsListChangedValidationTests
{
    [Fact]
    public async Task Repeated_notification_member_is_a_request_error()
    {
        using var rig = new EventsListRig();

        var context = new DefaultHttpContext
        {
            RequestServices = rig.Services
        };

        context.Request.Headers.Accept = "text/event-stream";

        const string parameters = """
            {
                "notifications": {
                    "eventsListChanged": true,
                    "eventsListChanged": true
                }
            }
            """;

        var reply = await McpDispatch.CallAsync(
            context,
            PollWire.Request("subscriptions/listen", parameters),
            null);

        Assert.Equal(400, reply.Status);

        GoldenJson.AssertByteExact(
            PollWire.Failure(
                -32602,
                "Invalid params: eventsListChanged"),
            reply.Body);

        Assert.Empty(rig.Registry.Open);
    }
}
