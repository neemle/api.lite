using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewSecurityTests
{
    // 803 provenance: APIL-116, pass FULL, round 2.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC3] access revoked between two occurrences "
        + "ends the delivery before the second")]
    public async Task Revocation_between_occurrences_ends_delivery()
    {
        var admitted = 1;
        var writes = 0;

        var security = new McpToolSecurity(
            McpToolAccess.Public,
            _ => Task.FromResult(
                Volatile.Read(ref admitted) == 1));

        using var rig = new PushRig(security: security);

        var from = await rig.HeadAsync();

        await rig.PublishAsync("evt_1");
        await rig.PublishAsync("evt_2");

        var call = await rig.ActiveAsync(
            new PushAsk(Params(from))
            {
                Gate = _ =>
                {
                    if (Interlocked.Increment(ref writes) == 2)
                    {
                        Volatile.Write(ref admitted, 0);
                    }

                    return Task.CompletedTask;
                }
            });

        try
        {
            Assert.Equal("evt_1", await call.EventIdAsync());

            await call.TerminatedAsync(PushRig.Revoked);

            Assert.Equal(
                (0, 0, 0),
                (
                    call.Sink.Unread,
                    rig.Streams.Count,
                    rig.Budget.Taken
                ));
        }
        finally
        {
            await call.CloseAsync();
        }
    }

    // 803 provenance: APIL-116, pass FULL, round 2.
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a repeated params member the method reads "
        + "is -32602 naming it, and takes no slot")]
    [InlineData(
        "events/poll",
        """{"name":"orders","name":"orders"}""",
        "name")]
    [InlineData(
        "events/poll",
        """{"name":"orders","maxEvents":1,"maxEvents":2}""",
        "maxEvents")]
    [InlineData(
        "events/stream",
        """{"name":"orders","cursor":null,"cursor":null}""",
        "cursor")]
    [InlineData(
        "events/stream",
        """{"name":"orders","heartbeatMs":1000,"heartbeatMs":2000}""",
        "heartbeatMs")]
    [InlineData(
        "events/stream",
        """{"name":"orders","maxAgeMs":1000,"maxAgeMs":2000}""",
        "maxAgeMs")]
    public async Task Repeated_consumed_parameter_is_refused(
        string method,
        string parameters,
        string member)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(
            new PushAsk(parameters)
            {
                Method = method
            });

        using var response = JsonDocument.Parse(
            await call.RefusedAsync());

        var error = response.RootElement.GetProperty("error");

        Assert.Equal(-32602, error.GetProperty("code").GetInt32());

        Assert.Contains(
            member,
            error.GetProperty("message").GetString()!);

        Assert.Equal(0, rig.Budget.Taken);
        Assert.Equal(0, rig.Streams.Count);
    }

    // 803 provenance: APIL-116, pass FULL, round 2.
    [Theory(DisplayName = "[SEC][UC-044] [APIL-116 AC6] a repeated member of the listen filter "
        + "is -32602 naming it, and takes no slot")]
    [InlineData(
        """
        {
            "notifications": {},
            "notifications": {}
        }
        """,
        "notifications")]
    [InlineData(
        """
        {
            "notifications": {
                "toolsListChanged": true,
                "toolsListChanged": false
            }
        }
        """,
        "toolsListChanged")]
    public async Task Listen_refuses_repeated_consumed_members(
        string parameters,
        string member)
    {
        var rig = new McpListenRig();

        var call = await rig.StartAsync(parameters);

        await call.EndedAsync();

        using var response = JsonDocument.Parse(
            await call.Sink.NextAsync());

        var error = response.RootElement.GetProperty("error");

        Assert.Equal(-32602, error.GetProperty("code").GetInt32());

        Assert.Contains(
            member,
            error.GetProperty("message").GetString()!);

        Assert.Equal(0, rig.Budget.Taken);
        Assert.Empty(rig.Registry.Open);
    }
}
