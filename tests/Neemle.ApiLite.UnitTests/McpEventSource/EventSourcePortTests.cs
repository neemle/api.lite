using Xunit;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourcePortTests
{
    private const string At100 = "AAZvcmRlcnMAAAAAAAABAJimrb53U8k71HLcsYAU0Rs";
    private const string At101 = "AAZvcmRlcnMAAAAAAAABAYSYfKRe3bexhp9lnYbVlcU";
    private const string At102 = "AAZvcmRlcnMAAAAAAAABAhndqWQop0N3ITPHDWv0yao";
    private const string At103 = "AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u-MbzwVkEeDdw";
    private const string MadeId = "evt_-_v7-_v7-_v7-_v7-_v7-w";
    private const long HighBits = unchecked((long)0xC000_0000_0000_0100);

    [Fact(DisplayName = "[UC-045] [APIL-165 AC1] a null cursor is from now; the cursor from before three publishes "
        + "returns them in order; the last cursor then returns none (golden literals)")]
    public async Task The_golden_read_of_three_occurrences()
    {
        var source = Source(random: new EventSourceRandom(HighBits));
        var before = await Read(source, null);

        McpEventOccurrence[] published =
        [
            await Publish(source, data: "{\"n\":1}"), await Publish(source, data: "{\"n\":2}"),
            await Publish(source, data: "{\"n\":3}"),
        ];
        var now = await Read(source, null);
        var after = await Read(source, before.Cursor);
        var again = await Read(source, after.Cursor);

        Assert.Equal((At100, 0, false, false), (before.Cursor, before.Events.Count, before.Truncated, before.HasMore));
        Assert.Equal((At103, 0, false, false), (now.Cursor, now.Events.Count, now.Truncated, now.HasMore));
        Assert.Equal([At101, At102, At103], published.Select(e => e.Cursor));
        Assert.Equal([At101, At102, At103], after.Events.Select(e => e.Cursor));
        Assert.Equal(["{\"n\":1}", "{\"n\":2}", "{\"n\":3}"], after.Events.Select(e => e.Data.GetRawText()));
        Assert.All(after.Events, e => Assert.Equal(
            (MadeId, "orders", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            (e.EventId, e.Name, e.Timestamp)));
        Assert.Equal((At103, false, false), (after.Cursor, after.Truncated, after.HasMore));
        Assert.Equal((At103, 0), (again.Cursor, again.Events.Count));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC2] a ring of 2 after 3 publications answers the last 2 and "
        + "truncated to the first cursor, and nothing truncated to the cursor just before them")]
    public async Task A_full_ring_reports_the_gap()
    {
        var source = Source(o => o.EventRingCapacity = 2);
        var first = await From(source);
        var one = await Publish(source, id: "one");
        await Publish(source, id: "two");
        await Publish(source, id: "three");

        var lost = await Read(source, first);
        var whole = await Read(source, one.Cursor);

        Assert.Equal(["two", "three"], Ids(lost));
        Assert.True(lost.Truncated);
        Assert.False(lost.HasMore);
        Assert.Equal(["two", "three"], Ids(whole));
        Assert.False(whole.Truncated);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC3] maxEvents absent is 100: 101 stored answer 100 with hasMore, and "
        + "the answered cursor reads the one left")]
    public async Task The_default_page_is_a_hundred()
    {
        var source = Source();
        var first = await From(source);
        for (var i = 0; i < 101; i++) await Publish(source, id: $"e{i}");

        var page = await Read(source, first);
        var rest = await Read(source, page.Cursor);

        Assert.Equal((100, true, page.Events[^1].Cursor), (page.Events.Count, page.HasMore, page.Cursor));
        Assert.Equal((false, "e100"), (rest.HasMore, Assert.Single(rest.Events).EventId));
    }

    [Theory(DisplayName = "[UC-045] [APIL-165 AC3] of 5 stored, maxEvents 1 answers 1 with hasMore, 5 and the bound "
        + "answer 5 without")]
    [InlineData(1, 1, true)]
    [InlineData(5, 5, false)]
    [InlineData(1000, 5, false)]
    public async Task The_accepted_maxEvents(int asked, int answered, bool more)
    {
        var source = Source();
        var first = await From(source);
        for (var i = 0; i < 5; i++) await Publish(source);

        var page = await source.ReadAsync(new McpEventRead("orders") { Cursor = first, MaxEvents = asked });

        Assert.Equal((answered, more, false), (page.Events.Count, page.HasMore, page.Truncated));
    }

    [Theory(DisplayName = "[UC-045] [APIL-165 AC3] maxEvents 0, a negative one and the bound plus one are refused "
        + "naming maxEvents")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task The_refused_maxEvents(int asked)
    {
        var read = new McpEventRead("orders") { MaxEvents = asked };

        var refused = await Assert.ThrowsAsync<McpEventRefusedException>(async () => await Source().ReadAsync(read));

        Assert.Equal(("maxEvents", "Invalid params: maxEvents is between 1 and 1000"),
            (refused.Member, refused.Message));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC3] a bound under 100 is the default page")]
    public async Task A_small_bound_is_the_default()
    {
        var source = Source(o => o.EventMaxEventsBound = 3);
        var first = await From(source);
        for (var i = 0; i < 4; i++) await Publish(source);

        var page = await Read(source, first);

        Assert.Equal((3, true), (page.Events.Count, page.HasMore));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC3] an occurrence aged exactly maxAge is answered and one aged a "
        + "millisecond more is not, which truncated says; without maxAge any age is answered")]
    public async Task The_age_window_is_inclusive()
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        var first = await From(source);
        await Publish(source);
        time.Advance(TimeSpan.FromSeconds(10));
        var read = new McpEventRead("orders") { Cursor = first, MaxAge = TimeSpan.FromSeconds(10) };

        var exactly = await source.ReadAsync(read);
        time.Advance(TimeSpan.FromMilliseconds(1));
        var older = await source.ReadAsync(read);
        time.Advance(TimeSpan.FromDays(365));
        var any = await Read(source, first);

        Assert.Equal((1, false), (exactly.Events.Count, exactly.Truncated));
        Assert.Equal((0, true, false, exactly.Cursor),
            (older.Events.Count, older.Truncated, older.HasMore, older.Cursor));
        Assert.Equal((1, false), (any.Events.Count, any.Truncated));
    }

    [Theory(DisplayName = "[UC-045] [APIL-165] truncated says that the age window left out an occurrence after the "
        + "cursor: none, some and all of them")]
    [InlineData(60, 0, "old,new", false)]
    [InlineData(5, 0, "new", true)]
    [InlineData(5, 10, "", true)]
    public async Task The_age_window_is_reported(int maxAge, int later, string answered, bool truncated)
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        var first = await From(source);
        await Publish(source, id: "old");
        time.Advance(TimeSpan.FromSeconds(10));
        await Publish(source, id: "new");
        time.Advance(TimeSpan.FromSeconds(later));

        var batch = await source.ReadAsync(
            new McpEventRead("orders") { Cursor = first, MaxAge = TimeSpan.FromSeconds(maxAge) });

        Assert.Equal((answered, truncated, false), (string.Join(',', Ids(batch)), batch.Truncated, batch.HasMore));
        Assert.Equal(await From(source), batch.Cursor);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] an occurrence left out by age is reported on the page that passes it "
        + "and not on the next; one before the cursor is not reported")]
    public async Task The_age_gap_is_reported_once()
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        var first = await From(source);
        var old = await Publish(source, id: "old");
        time.Advance(TimeSpan.FromSeconds(10));
        await Publish(source, id: "new1");
        await Publish(source, id: "new2");
        var read = new McpEventRead("orders") { Cursor = first, MaxAge = TimeSpan.FromSeconds(5), MaxEvents = 1 };

        var one = await source.ReadAsync(read);
        var two = await source.ReadAsync(read with { Cursor = one.Cursor });
        var past = await source.ReadAsync(read with { Cursor = old.Cursor, MaxEvents = null });

        Assert.Equal(("new1", true, true), (string.Join(',', Ids(one)), one.Truncated, one.HasMore));
        Assert.Equal(("new2", false, false), (string.Join(',', Ids(two)), two.Truncated, two.HasMore));
        Assert.Equal(("new1,new2", false), (string.Join(',', Ids(past)), past.Truncated));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC5] an old occurrence of other arguments does not make a read "
        + "truncated")]
    public async Task Another_argument_set_ages_unseen()
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        var first = await From(source);
        await Publish(source, arguments: "{\"owner\":\"bob\"}", id: "theirs");
        time.Advance(TimeSpan.FromSeconds(10));
        await Publish(source, id: "mine");

        var batch = await source.ReadAsync(
            new McpEventRead("orders") { Cursor = first, MaxAge = TimeSpan.FromSeconds(5) });

        Assert.Equal(("mine", false), (string.Join(',', Ids(batch)), batch.Truncated));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] a read from now is never truncated by age")]
    public async Task From_now_nothing_is_left_out()
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        await Publish(source);
        time.Advance(TimeSpan.FromSeconds(10));

        var batch = await source.ReadAsync(new McpEventRead("orders") { MaxAge = TimeSpan.FromMilliseconds(1) });

        Assert.Equal((0, false, false), (batch.Events.Count, batch.Truncated, batch.HasMore));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165] only a publication makes a ring: reads of names never published "
        + "keep nothing, also when their cursor is refused")]
    public async Task A_read_makes_no_ring()
    {
        var source = Source();
        var ahead = Source();
        var beyond = (await Publish(ahead, "ghost")).Cursor;
        for (var i = 0; i < 5; i++)
            await Read(source, await From(source, $"n{i}"), $"n{i}");
        await RefusedCursor(source, beyond, "ghost");
        var before = source.RingCount;

        await Publish(source);
        await Read(source, null, "parcels");

        Assert.Equal((0, 1), (before, source.RingCount));
    }

    [Theory(DisplayName = "[UC-045] [APIL-165 AC3] maxAge zero, a negative one and the bound plus one millisecond "
        + "are refused naming maxAgeMs; the bound is accepted")]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(86400001L)]
    public async Task The_refused_ages(long milliseconds)
    {
        var source = Source();
        var read = new McpEventRead("orders") { MaxAge = TimeSpan.FromMilliseconds(milliseconds) };

        var refused = await Assert.ThrowsAsync<McpEventRefusedException>(async () => await source.ReadAsync(read));
        await source.ReadAsync(read with { MaxAge = TimeSpan.FromMilliseconds(86400000) });

        Assert.Equal(("maxAgeMs", "Invalid params: maxAgeMs is between 1 and 86400000"),
            (refused.Member, refused.Message));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] names are compared without regard to case: one ring, the published "
        + "spelling on the occurrence, the caller ignored")]
    public async Task One_ring_for_the_spellings_of_a_name()
    {
        var source = Source();
        var first = await From(source, "ORDERS");
        await Publish(source, "Orders", id: "one");
        var read = new McpEventRead("orders") { Cursor = first, Caller = new McpCaller("alice") };

        var batch = await source.ReadAsync(read);

        Assert.Equal("alice", read.Caller!.UserId);
        Assert.Equal("Orders", Assert.Single(batch.Events).Name);
        Assert.Equal(batch.Cursor, batch.Events[0].Cursor);
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] a missing request or option set and a cancelled call are refused "
        + "before anything is stored")]
    public async Task Missing_and_cancelled_calls()
    {
        var source = Source();
        var first = await From(source);
        var cancelled = new CancellationToken(true);
        var publication = new McpEventPublication("orders", Json("{}"));

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await source.PublishAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await source.ReadAsync(null!));
        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await source.PublishAsync(publication, cancelled));
        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await source.ReadAsync(new McpEventRead("orders"), cancelled));
        Assert.Throws<ArgumentNullException>(() => new InMemoryMcpEventSource(null!));
        Assert.Throws<ArgumentNullException>(() => new InMemoryMcpEventSource(new McpOptions(), null!));
        Assert.Empty((await Read(source, first)).Events);
    }
}
