using Xunit;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourceIsolationTests
{
    private const string Alice = "{\"owner\":\"alice\"}";
    private const string Bob = "{\"owner\":\"bob\"}";

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC5] a read of one argument set answers only its occurrences, in "
        + "both directions and for two callers")]
    public async Task Each_argument_set_reads_its_own()
    {
        var source = Source();
        var first = await From(source);
        foreach (var (arguments, id) in new[] { (Alice, "a1"), (Bob, "b1"), (Alice, "a2"), (Bob, "b2") })
            await Publish(source, arguments: arguments, id: id);

        var alice = await source.ReadAsync(new McpEventRead("orders")
        {
            Arguments = Json(Alice), Cursor = first, Caller = new McpCaller("alice"),
        });
        var bob = await source.ReadAsync(new McpEventRead("orders")
        {
            Arguments = Json(Bob), Cursor = first, Caller = new McpCaller("bob"),
        });

        Assert.Equal(["a1", "a2"], Ids(alice));
        Assert.Equal(["b1", "b2"], Ids(bob));
        Assert.Empty((await Read(source, first)).Events);
        Assert.Empty((await Read(source, first, arguments: "{\"owner\":\"carol\"}")).Events);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC5] arguments are one set whatever the member order, the string "
        + "escaping, the spacing or the way of writing no arguments")]
    [InlineData("{\"a\":1,\"b\":[true,null,\"x\"]}", "{ \"b\" : [true, null, \"\\u0078\"], \"\\u0061\": 1 }")]
    [InlineData("{\"o\":{\"y\":2,\"x\":1}}", "{\"o\":{\"x\":1,\"y\":2}}")]
    [InlineData("{}", null)]
    [InlineData(null, "null")]
    [InlineData("null", "{}")]
    public async Task Equal_sets(string? published, string? read)
    {
        var source = Source();
        var first = await From(source);
        await Publish(source, arguments: published);

        Assert.Single((await Read(source, first, arguments: read)).Events);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC5] a different value, type, number text or array order is a "
        + "different set")]
    [InlineData("{\"a\":1}", "{\"a\":1.0}")]
    [InlineData("{\"a\":1}", "{\"a\":\"1\"}")]
    [InlineData("{\"a\":[1,2]}", "{\"a\":[2,1]}")]
    [InlineData("{\"a\":1}", "{\"A\":1}")]
    [InlineData("{\"a\":1}", "{}")]
    public async Task Different_sets(string published, string read)
    {
        var source = Source();
        var first = await From(source);
        await Publish(source, arguments: published);

        Assert.Empty((await Read(source, first, arguments: read)).Events);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC5] arguments that were never given are the undefined element too")]
    public async Task An_undefined_element_is_no_arguments()
    {
        var source = Source();
        var first = await From(source);
        await Publish(source);

        var batch = await source.ReadAsync(
            new McpEventRead("orders") { Arguments = default(System.Text.Json.JsonElement), Cursor = first });

        Assert.Single(batch.Events);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC5] a page over one set resumes at its last occurrence and ends at "
        + "the head of the ring")]
    public async Task Paging_skips_the_other_sets()
    {
        var source = Source();
        var first = await From(source);
        foreach (var (arguments, id) in new[] { (Alice, "a1"), (Bob, "b1"), (Alice, "a2"), (Bob, "b2") })
            await Publish(source, arguments: arguments, id: id);
        var read = new McpEventRead("orders") { Arguments = Json(Alice), Cursor = first, MaxEvents = 1 };

        var one = await source.ReadAsync(read);
        var two = await source.ReadAsync(read with { Cursor = one.Cursor });

        Assert.Equal((true, "a1", one.Events[0].Cursor), (one.HasMore, one.Events[0].EventId, one.Cursor));
        Assert.Equal((false, "a2"), (two.HasMore, Assert.Single(two.Events).EventId));
        Assert.Equal(await From(source), two.Cursor);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC5] a set whose occurrences were pushed out by another set is told "
        + "truncated and given nothing of the other")]
    public async Task Eviction_by_another_set_is_reported()
    {
        var source = Source(o => o.EventRingCapacity = 2);
        var first = await From(source);
        await Publish(source, arguments: Alice);
        await Publish(source, arguments: Bob);
        await Publish(source, arguments: Bob);

        var batch = await Read(source, first, arguments: Alice);

        Assert.Equal((true, 0, false), (batch.Truncated, batch.Events.Count, batch.HasMore));
    }
}
