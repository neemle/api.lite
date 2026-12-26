using System.Buffers.Binary;
using System.Buffers.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class EventSourceDirectTests
{
    private const long Start = 0x100;

    private sealed class Draws : McpRandomSource
    {
        internal override void Fill(Span<byte> destination)
        {
            if (destination.Length == sizeof(long)) BinaryPrimitives.WriteInt64BigEndian(destination, Start);
            else destination.Fill(0xFB);
        }
    }

    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static InMemoryMcpEventSource Source(Action<McpOptions>? configure = null)
    {
        var options = new McpOptions
        {
            EventCursorKey = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray(),
            TimeProvider = new ManualTimeProvider(),
        };
        configure?.Invoke(options);
        return new InMemoryMcpEventSource(options, new Draws());
    }

    private static async Task<string> Refused(Func<Task> call) =>
        (await Assert.ThrowsAsync<McpEventRefusedException>(call)).Member;

    private static Task<string> Publication(IMcpEventSource source, McpEventPublication publication) =>
        Refused(async () => await source.PublishAsync(publication));

    private static Task<string> Request(IMcpEventSource source, McpEventRead read) =>
        Refused(async () => await source.ReadAsync(read));

    [Fact(DisplayName = "[SEC][UC-045] APIL-165 AC1 AC2 AC4 AC5 a directly instantiated source publishes, pages, "
        + "isolates by arguments, reports a gap and answers the openssl-derived cursor")]
    public async Task The_source_publishes_and_reads()
    {
        var source = Source(o => o.EventRingCapacity = 2);
        var first = (await source.ReadAsync(new McpEventRead("orders"))).Cursor;
        var mine = Json("{\"b\":[1,\"x\",true,{}],\"a\":null}");
        for (var i = 0; i < 3; i++)
            await source.PublishAsync(new McpEventPublication("orders", Json("{}")) { Arguments = mine });
        var read = new McpEventRead("orders")
        {
            Arguments = mine, Cursor = first, MaxEvents = 1, MaxAge = TimeSpan.FromSeconds(1),
            Caller = new McpCaller("alice"),
        };

        var one = await source.ReadAsync(read);
        var two = await source.ReadAsync(read with { Cursor = one.Cursor });
        var other = await source.ReadAsync(read with { Arguments = default(JsonElement) });

        Assert.Equal("AAZvcmRlcnMAAAAAAAABAJimrb53U8k71HLcsYAU0Rs", first);
        Assert.Equal((true, true, 1), (one.Truncated, one.HasMore, one.Events.Count));
        Assert.Equal((false, false, 1), (two.Truncated, two.HasMore, two.Events.Count));
        Assert.Equal("AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u-MbzwVkEeDdw", two.Cursor);
        Assert.Empty(other.Events);
        Assert.Equal("alice", read.Caller!.UserId);
        var occurrence = one.Events[0];
        Assert.Equal(
            ("evt_-_v7-_v7-_v7-_v7-_v7-w", "orders", "{}", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            (occurrence.EventId, occurrence.Name, occurrence.Data.GetRawText(), occurrence.Timestamp));
        Assert.NotEmpty(occurrence.Cursor);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-165 a directly instantiated source reports the age gap, keeps its own "
        + "copy of a payload and makes a ring only when something is published")]
    public async Task The_source_reports_age_and_copies()
    {
        var time = new ManualTimeProvider();
        var source = Source(o => o.TimeProvider = time);
        var first = (await source.ReadAsync(new McpEventRead("orders"))).Cursor;
        var rings = source.RingCount;
        var whole = Json("{\"e\":{\"n\":1}}");
        var part = whole.GetProperty("e");

        var published = await source.PublishAsync(new McpEventPublication("orders", part));
        time.Advance(TimeSpan.FromSeconds(2));
        var aged = await source.ReadAsync(
            new McpEventRead("orders") { Cursor = first, MaxAge = TimeSpan.FromSeconds(1) });

        Assert.Equal((0, 1), (rings, source.RingCount));
        Assert.Equal((0, true), (aged.Events.Count, aged.Truncated));
        Assert.False(JsonMarshal.GetRawUtf8Value(whole).Overlaps(JsonMarshal.GetRawUtf8Value(published.Data)));
    }

    [Fact(DisplayName = "[UC-045] APIL-165 a directly instantiated source does not turn its timestamps back with "
        + "the clock")]
    public async Task The_source_keeps_its_timestamps_in_order()
    {
        var later = new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero);
        var clock = new SetClock { Now = later };
        var source = Source(o => o.TimeProvider = clock);

        var one = await source.PublishAsync(new McpEventPublication("orders", Json("{}")));
        clock.Now = later.AddSeconds(-10);
        var two = await source.PublishAsync(new McpEventPublication("orders", Json("{}")));

        Assert.Equal((later, later), (one.Timestamp, two.Timestamp));
    }

    private sealed class SetClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-165 AC4 a directly instantiated source refuses every bad cursor")]
    public async Task The_source_refuses_bad_cursors()
    {
        var source = Source();
        var parcel = (await source.PublishAsync(new McpEventPublication("parcels", Json("{}")))).Cursor;
        var good = (await source.ReadAsync(new McpEventRead("orders"))).Cursor;
        var ahead = (await Source(o => o.EventRingCapacity = 9).PublishAsync(
            new McpEventPublication("orders", Json("{}")))).Cursor;
        var lost = Base64Url.DecodeFromChars(good);
        lost[1] ^= 1;
        var tampered = Base64Url.DecodeFromChars(good);
        tampered[^1] ^= 1;
        string[] bad =
        [
            new string('A', 548), "A", "**", "__", "--", "AAAA", good[..^1] + "t",
            Base64Url.EncodeToString(lost), Base64Url.EncodeToString(tampered), parcel, ahead,
        ];

        foreach (var cursor in bad)
            Assert.Equal("cursor", await Request(source, new McpEventRead("orders") { Cursor = cursor }));
        Assert.Equal(8, source.Cursors.Decoded);
        Assert.Equal("cursor", await Request(Source(), new McpEventRead("parcels") { Cursor = parcel }));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-165 AC3 AC6 a directly instantiated source refuses every bound and "
        + "shape, on publish and on read")]
    public async Task The_source_refuses_bad_members()
    {
        var source = Source(o =>
        {
            o.EventArgumentsMaxBytes = 40;
            o.EventArgumentsMaxDepth = 2;
            o.EventPayloadMaxBytes = 200;
            o.EventMaxEventsBound = 5;
            o.EventMaxAgeMsBound = 10;
        });
        var data = Json("{}");

        await source.PublishAsync(new McpEventPublication("o", data) { Arguments = Json("null"), EventId = "id" });
        foreach (var arguments in new[]
        {
            "1", "{\"k\":\"" + new string('s', 40) + "\"}", "{\"a\":{\"b\":{}}}", "{\"a\":[[]]}",
            "{\"a\":\"\\ud800\"}", "{\"a\":1,\"a\":2}",
        })
            Assert.Equal("arguments", await Publication(source, new("o", data) { Arguments = Json(arguments) }));
        foreach (var payload in new[] { default, Json("\"" + new string('s', 200) + "\""), Json("[\"\\ud800\"]") })
            Assert.Equal("data", await Publication(source, new("o", payload)));
        Assert.Equal("data", await Publication(Source(), new("o", Deep(65))));
        Assert.Equal("name", await Publication(source, new("", data)));
        Assert.Equal("name", await Request(source, new("a" + (char)0xD800)));
        Assert.Equal("eventId", await Publication(source, new("o", data) { EventId = "\n" }));
        foreach (var events in new[] { 0, 6 })
            Assert.Equal("maxEvents", await Request(source, new("o") { MaxEvents = events }));
        foreach (var age in new[] { 0, 11 })
            Assert.Equal("maxAgeMs", await Request(source, new("o") { MaxAge = TimeSpan.FromMilliseconds(age) }));
    }

    private static JsonElement Deep(int levels)
    {
        using var document = JsonDocument.Parse(
            new string('[', levels) + new string(']', levels), new JsonDocumentOptions { MaxDepth = levels });
        return document.RootElement.Clone();
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-165 AC3 AC4 the options refuse a short key and every value out of range")]
    public void The_options_refuse_out_of_range_values()
    {
        var options = new McpOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.EventCursorKey = new byte[31]);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.EventRingCapacity = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.EventArgumentsMaxDepth = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.EventArgumentsMaxDepth = 65);
        options.EventCursorKey = default;
        Assert.Equal((0, 65536), (options.EventCursorKey.Length, options.EventPayloadMaxBytes));
    }

    [Fact(DisplayName = "[UC-045] APIL-165 the registered source of a real service collection is the in-memory one "
        + "and keeps its own random key")]
    public async Task The_registered_source_serves()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var source = provider.GetRequiredService<IMcpEventSource>();
        var cursor = (await source.ReadAsync(new McpEventRead("orders"))).Cursor;
        await source.PublishAsync(new McpEventPublication("orders", Json("{}")));

        var batch = await source.ReadAsync(new McpEventRead("orders") { Cursor = cursor });

        Assert.IsType<InMemoryMcpEventSource>(source);
        Assert.Single(batch.Events);
        var foreign = new InMemoryMcpEventSource(new McpOptions());
        Assert.Equal("cursor", await Request(foreign, new McpEventRead("orders") { Cursor = cursor }));
    }
}
