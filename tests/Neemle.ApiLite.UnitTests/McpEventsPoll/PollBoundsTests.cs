using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollBoundsTests
{
    private static bool Truncated(string body) => Result(body).GetProperty("truncated").GetBoolean();

    private static bool HasMore(string body) => Result(body).GetProperty("hasMore").GetBoolean();

    [Fact(DisplayName = "[UC-045] [APIL-111 AC2] a ring of 2 after three publications answers the last 2 with "
                        + "truncated true and no error")]
    public async Task Eviction_is_truncation()
    {
        using var rig = new PollRig(options => options.EventRingCapacity = 2);
        var from = await rig.From();
        for (var i = 1; i <= 3; i++) await rig.Publish($"evt_{i}");

        var reply = await rig.PollAsync(Params(from));

        Assert.Equal(200, reply.Status);
        Assert.Equal(["evt_2", "evt_3"], Ids(reply.Body));
        Assert.True(Truncated(reply.Body));
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC2] an occurrence aged exactly maxAgeMs is included, one millisecond "
                        + "more leaves it out with truncated true, also with no event left")]
    public async Task The_age_window()
    {
        using var rig = new PollRig();
        var from = await rig.From();
        await rig.Publish("evt_1");

        rig.Clock.Advance(TimeSpan.FromMilliseconds(1000));
        var at = await rig.PollAsync(Params(from, "\"maxAgeMs\":1000"));
        rig.Clock.Advance(TimeSpan.FromMilliseconds(1));
        var past = await rig.PollAsync(Params(from, "\"maxAgeMs\":1000"));
        var now = await rig.PollAsync(Params(null, "\"maxAgeMs\":1000"));

        Assert.Equal(["evt_1"], Ids(at.Body));
        Assert.False(Truncated(at.Body));
        Assert.Empty(Ids(past.Body));
        Assert.True(Truncated(past.Body));
        Assert.False(Truncated(now.Body));
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC2] maxEvents 1 with 2 available answers one with hasMore true and "
                        + "truncated false, and the next poll the other")]
    public async Task Paging()
    {
        using var rig = new PollRig();
        var from = await rig.From();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");

        var first = await rig.PollAsync(Params(from, "\"maxEvents\":1"));
        var second = await rig.PollAsync(Params(Result(first.Body).GetProperty("cursor").GetString()));

        Assert.Equal(["evt_1"], Ids(first.Body));
        Assert.True(HasMore(first.Body));
        Assert.False(Truncated(first.Body));
        Assert.Equal(["evt_2"], Ids(second.Body));
        Assert.False(HasMore(second.Body));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC2] maxEvents and maxAgeMs outside 1 to the bound, or no whole "
                          + "number, answer -32602 naming the member")]
    [InlineData("maxEvents", "0")]
    [InlineData("maxEvents", "-1")]
    [InlineData("maxEvents", "11")]
    [InlineData("maxEvents", "\"1\"")]
    [InlineData("maxEvents", "1.5")]
    [InlineData("maxEvents", "true")]
    [InlineData("maxEvents", "2147483648")]
    [InlineData("maxEvents", "18446744073709551616")]
    [InlineData("maxAgeMs", "0")]
    [InlineData("maxAgeMs", "-1")]
    [InlineData("maxAgeMs", "11")]
    [InlineData("maxAgeMs", "\"1\"")]
    [InlineData("maxAgeMs", "1.5")]
    [InlineData("maxAgeMs", "true")]
    [InlineData("maxAgeMs", "2147483648")]
    [InlineData("maxAgeMs", "18446744073709551616")]
    public async Task Refused_values(string member, string value)
    {
        using var rig = Bounded();

        var reply = await rig.PollAsync(Params(null, $"\"{member}\":{value}"));

        Assert.Equal(200, reply.Status);
        Assert.Contains("\"code\":-32602", reply.Body, StringComparison.Ordinal);
        Assert.Contains($"\"message\":\"Invalid params: {member}", reply.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC2] the bound itself and 1 are accepted")]
    [InlineData("maxEvents", "10")]
    [InlineData("maxEvents", "1")]
    [InlineData("maxAgeMs", "10")]
    [InlineData("maxAgeMs", "1")]
    public async Task Accepted_values(string member, string value)
    {
        using var rig = Bounded();

        var reply = await rig.PollAsync(Params(null, $"\"{member}\":{value}"));

        Assert.Empty(Ids(reply.Body));
    }

    private static PollRig Bounded() => new(options =>
    {
        options.EventMaxEventsBound = 10;
        options.EventMaxAgeMsBound = 10;
    });
}
