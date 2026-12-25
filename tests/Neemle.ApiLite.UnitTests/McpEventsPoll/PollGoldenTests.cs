using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollGoldenTests
{
    private const string Head = """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    private const string At = ""","name":"orders","timestamp":"2026-01-01T00:00:00+00:00","data":""";

    private static string Event(int number) =>
        "{\"eventId\":\"evt_" + number + "\"" + At + "{\"n\":" + number + "}}";

    private static string Tail(string body, int next = 30000) =>
        "],\"cursor\":\"" + Result(body).GetProperty("cursor").GetString()
        + "\",\"truncated\":false,\"hasMore\":false,\"nextPollMs\":" + next + "}}";

    [Fact(DisplayName = "[UC-045] [APIL-111 AC1] a poll after three publications answers exactly the golden JSON, the "
                        + "events in order and no cursor per event, and the returned cursor answers none")]
    public async Task The_poll_is_the_golden()
    {
        using var rig = new PollRig();
        var from = await rig.From();
        for (var i = 1; i <= 3; i++) await rig.Publish($"evt_{i}", "{\"n\":" + i + "}");

        var reply = await rig.PollAsync(Params(from));
        var again = await rig.PollAsync(Params(Result(reply.Body).GetProperty("cursor").GetString()));

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Head + Event(1) + "," + Event(2) + "," + Event(3) + Tail(reply.Body), reply.Body);
        GoldenJson.AssertByteExact(Head + Tail(again.Body), again.Body);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC1] a null and an absent cursor answer no event and a cursor from now")]
    [InlineData("""{"name":"orders","cursor":null}""")]
    [InlineData("""{"name":"orders"}""")]
    [InlineData("""{"name":"orders","arguments":null,"maxEvents":null,"maxAgeMs":null}""")]
    public async Task From_now(string parameters)
    {
        using var rig = new PollRig();
        await rig.Publish("evt_1");

        var reply = await rig.PollAsync(parameters);
        await rig.Publish("evt_2");
        var next = await rig.PollAsync(Params(Result(reply.Body).GetProperty("cursor").GetString()));

        GoldenJson.AssertByteExact(Head + Tail(reply.Body), reply.Body);
        Assert.Equal(["evt_2"], Ids(next.Body));
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC9] two instances over one source and key answer the same bytes, and "
                        + "nextPollMs is the option")]
    public async Task Two_instances_answer_alike()
    {
        var shared = EventSourceRig.Source(options => options.EventCursorKey = EventSourceRig.Key);
        void Share(IServiceCollection services) => services.AddSingleton<IMcpEventSource>(shared);
        using var first = new PollRig(options => options.EventNextPollMs = 5, Share);
        using var second = new PollRig(options => options.EventNextPollMs = 5, Share);
        var from = await first.From();
        await first.Publish("evt_1", "{\"n\":1}");

        var one = await first.PollAsync(Params(from));
        var other = await second.PollAsync(Params(from));

        GoldenJson.AssertByteExact(one.Body, other.Body);
        Assert.Equal(["evt_1"], Ids(one.Body));
        Assert.Equal(5, Result(one.Body).GetProperty("nextPollMs").GetInt32());
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC9] EventNextPollMs is over zero")]
    [InlineData(0)]
    [InlineData(-1)]
    public void EventNextPollMs_is_over_zero(int value)
    {
        var options = new McpOptions();

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => options.EventNextPollMs = value);

        Assert.StartsWith("EventNextPollMs is over zero", refused.Message, StringComparison.Ordinal);
        Assert.Equal(30000, options.EventNextPollMs);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC15] data nested 61, 62 and 64 levels is polled with HTTP 200 and "
                          + "arrives as published")]
    [InlineData(61)]
    [InlineData(62)]
    [InlineData(64)]
    public async Task Deep_data_is_polled(int levels)
    {
        using var rig = new PollRig();
        var from = await rig.From();
        await rig.Publish("evt_1", PollSchemas.Nested(levels));

        var reply = await rig.PollAsync(Params(from));

        Assert.Equal(200, reply.Status);
        Assert.Equal(PollSchemas.Nested(levels), Assert.Single(Events(reply.Body)).GetProperty("data").GetRawText());
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC1] a request id is answered as it was sent")]
    public async Task The_answer_is_a_response_to_the_request()
    {
        using var rig = new PollRig();

        var reply = await rig.PollAsync(Params());

        using var document = JsonDocument.Parse(reply.Body);
        Assert.Equal(1, document.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("2.0", document.RootElement.GetProperty("jsonrpc").GetString());
    }
}
