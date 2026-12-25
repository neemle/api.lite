using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollCursorTests
{
    private static async Task<string> RefusedAsync(PollRig rig, string cursor)
    {
        var reply = await rig.PollAsync(Params(cursor));
        Assert.Equal(200, reply.Status);
        return reply.Body;
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC4] a forged cursor and a cursor minted for another type answer "
                        + "byte-identical -32602 naming cursor")]
    public async Task Forged_and_foreign()
    {
        using var rig = new PollRig();
        rig.Registry.Add(EventsCoreFixtures.Type("refunds"));
        var own = await rig.From();
        var other = await rig.PollAsync(Params(name: "refunds"));
        var foreign = Result(other.Body).GetProperty("cursor").GetString()!;
        var forged = own[..^2] + (own[^2] == 'A' ? 'B' : 'A') + own[^1];

        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, forged));
        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, foreign));
        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, "not a cursor"));
        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, ""));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC4] a cursor under another key, and one from before a restart, "
                        + "answer the same refusal")]
    public async Task Another_key_and_a_restart()
    {
        using var rig = new PollRig();
        using var keyed = new PollRig(options => options.EventCursorKey = new byte[32]);
        using var before = new PollRig(options => options.EventCursorKey = default);
        using var after = new PollRig(options => options.EventCursorKey = default);

        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, await keyed.From()));
        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(after, await before.From()));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC4] 547 and 548 characters answer the same refusal, and only "
                          + "547 is decoded")]
    [InlineData(547, 1)]
    [InlineData(548, 0)]
    public async Task Long_cursors(int length, int decoded)
    {
        using var rig = new PollRig();

        GoldenJson.AssertByteExact(EventSourceRig.Refusal, await RefusedAsync(rig, new string('A', length)));

        Assert.Equal(decoded, Assert.IsType<InMemoryMcpEventSource>(rig.Source).Cursors.Decoded);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC4] a verified cursor older than what the ring holds answers "
                        + "truncated true")]
    public async Task An_old_cursor()
    {
        using var rig = new PollRig(options => options.EventRingCapacity = 1);
        var from = await rig.From();
        await rig.Publish("evt_1");
        await rig.Publish("evt_2");

        var reply = await rig.PollAsync(Params(from));

        Assert.True(Result(reply.Body).GetProperty("truncated").GetBoolean());
        Assert.Equal(["evt_2"], Ids(reply.Body));
    }
}
