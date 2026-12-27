using System.Buffers.Binary;
using System.Buffers.Text;
using System.Text;
using Xunit;
using Xunit.Abstractions;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourceCursorTests(ITestOutputHelper output)
{
    private const string Golden = "AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u-MbzwVkEeDdw";
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private static async Task<InMemoryMcpEventSource> Filled(
        McpRandomSource? random = null, Action<McpOptions>? configure = null, int count = 3)
    {
        var source = Source(configure, random);
        for (var i = 0; i < count; i++) await Publish(source);
        return source;
    }

    private static string Forged(string name, long position, int tag)
    {
        var text = Encoding.UTF8.GetBytes(name);
        var bytes = new byte[2 + text.Length + 8 + 16];
        new Random(tag).NextBytes(bytes);
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)text.Length);
        text.CopyTo(bytes, 2);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(2 + text.Length), position);
        return Base64Url.EncodeToString(bytes);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4a] forged bytes, well formed or not, answer the one refusal")]
    public async Task Forged_cursors()
    {
        var source = await Filled();
        var noise = new byte[41];
        new Random(4).NextBytes(noise);

        Assert.Equal(Refusal, await RefusedCursor(source, Forged("orders", 1001, 1)));
        Assert.Equal(Refusal, await RefusedCursor(source, Base64Url.EncodeToString(noise)));
        Assert.Equal(Refusal, await RefusedCursor(source, ""));
        Assert.Equal(Refusal, await RefusedCursor(source, "A"));
        Assert.Equal(Refusal, await RefusedCursor(source, "AAAA"));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4b] a cursor with a good MAC minted for another event type "
        + "answers the one refusal")]
    public async Task A_cursor_of_another_type()
    {
        var source = await Filled();
        var other = await Publish(source, "refunds");

        Assert.Equal(Refusal, await RefusedCursor(source, other.Cursor));
        Assert.Empty((await Read(source, other.Cursor, "refunds")).Events);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4c] [AC7] a cursor of a source with another key answers the one "
        + "refusal")]
    public async Task A_cursor_under_another_key()
    {
        var other = await Filled(configure: o => o.EventCursorKey = new byte[32]);
        var source = await Filled();
        var theirs = (await Read(other, null)).Cursor;

        Assert.Equal(Refusal, await RefusedCursor(source, theirs));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4d] a cursor of an earlier instance with a random key answers the "
        + "one refusal, with the injected and with the platform random source")]
    public async Task A_cursor_from_before_a_restart()
    {
        static void Drawn(McpOptions o) => o.EventCursorKey = default;
        var earlier = await Filled(new EventSourceRandom(1000, 1), Drawn);
        var later = await Filled(new EventSourceRandom(1000, 2), Drawn);
        var real = new InMemoryMcpEventSource(new McpOptions());
        var next = new InMemoryMcpEventSource(new McpOptions());

        Assert.Equal(Refusal, await RefusedCursor(later, await From(earlier)));
        Assert.Equal(Refusal, await RefusedCursor(next, await From(real)));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a verified cursor older than the ring answers truncated from "
        + "the oldest; one beyond the head answers the one refusal")]
    public async Task A_verified_cursor_out_of_the_ring()
    {
        var source = Source(o => o.EventRingCapacity = 2);
        var old = await From(source);
        for (var i = 0; i < 4; i++) await Publish(source, id: $"e{i}");
        var ahead = await Filled(count: 5);
        var behind = await Filled();

        var batch = await Read(source, old);

        Assert.True(batch.Truncated);
        Assert.Equal(["e2", "e3"], Ids(batch));
        Assert.Equal(Refusal, await RefusedCursor(behind, await From(ahead)));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC4] under a shared key a restarted or second instance never "
        + "resumes: a position below its ring is truncated, one beyond its head is refused")]
    [InlineData(5000L, true)]
    [InlineData(10L, false)]
    public async Task A_shared_key_does_not_share_rings(long secondStart, bool truncated)
    {
        var first = await Filled(new EventSourceRandom(1000));
        var cursor = await From(first);
        var second = await Filled(new EventSourceRandom(secondStart));

        if (!truncated)
        {
            Assert.Equal(Refusal, await RefusedCursor(second, cursor));
            return;
        }

        var batch = await Read(second, cursor);
        Assert.Equal((true, 3), (batch.Truncated, batch.Events.Count));
        var unknown = await Read(Source(random: new EventSourceRandom(secondStart)), cursor);
        Assert.Equal((true, 0), (unknown.Truncated, unknown.Events.Count));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a key of 1 to 31 bytes is refused")]
    [InlineData(1)]
    [InlineData(31)]
    public void A_short_key(int length)
    {
        var options = new McpOptions();

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => options.EventCursorKey = new byte[length]);

        Assert.Equal(length, refused.ActualValue);
        Assert.True(options.EventCursorKey.IsEmpty);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a key of 32 bytes or more is accepted and copied")]
    public void A_long_key_is_copied()
    {
        var key = Key;
        var options = new McpOptions { EventCursorKey = key };
        key[0] ^= 1;

        Assert.Equal(Key, options.EventCursorKey.ToArray());
        options.EventCursorKey = new byte[33];
        Assert.Equal(33, options.EventCursorKey.Length);
        options.EventCursorKey = default;
        Assert.True(options.EventCursorKey.IsEmpty);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a 128 character name of 384 bytes publishes and reads back "
        + "with a cursor of 547 characters, which reaches the MAC check")]
    public async Task The_longest_cursor()
    {
        var name = new string('€', 128);
        var source = Source();
        var first = await From(source, name);
        await Publish(source, name);

        var batch = await Read(source, first, name);
        var edited = first[..^2] + (first[^2] == 'A' ? 'B' : 'A') + first[^1];
        var decoded = source.Cursors.Decoded;

        Assert.Equal((384, 547, 547), (Encoding.UTF8.GetByteCount(name), first.Length, batch.Cursor.Length));
        Assert.Single(batch.Events);
        Assert.Equal(Refusal, await RefusedCursor(source, edited, name));
        Assert.Equal(decoded + 1, source.Cursors.Decoded);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a cursor over 547 characters is refused before any decoding")]
    [InlineData(548)]
    [InlineData(100000)]
    public async Task An_oversized_cursor_is_not_decoded(int length)
    {
        var source = Source();

        Assert.Equal(Refusal, await RefusedCursor(source, new string('A', length)));
        Assert.Equal(0, source.Cursors.Decoded);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC4] the decoder is strict: padding, the standard alphabet, "
        + "non-zero trailing bits and white space are refused")]
    [InlineData(Golden + "=")]
    [InlineData("AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u+MbzwVkEeDdw")]
    [InlineData("AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u-MbzwVkEeDdx")]
    [InlineData("AAZvcmRlcnMAAAAAAAAB AxgkTrUYa2u-MbzwVkEeDdw")]
    [InlineData(" " + Golden)]
    [InlineData(Golden + "\n")]
    [InlineData("AAZvcmRlcnMAAAAAAAABAxgkTrUYa2u-MbzwVkEeDd*")]
    public async Task The_decoder_is_strict(string cursor)
    {
        var source = await Filled(new EventSourceRandom(0x100));

        Assert.Empty((await Read(source, Golden)).Events);
        Assert.Equal(Refusal, await RefusedCursor(source, cursor));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] a slash in place of the underscore is refused")]
    public async Task The_slash_of_the_standard_alphabet()
    {
        var source = Source();
        var cursor = await From(source);
        for (var i = 0; i < 200 && !cursor.Contains('_'); i++) cursor = (await Publish(source)).Cursor;

        Assert.Contains('_', cursor);
        await Read(source, cursor);
        Assert.Equal(Refusal, await RefusedCursor(source, cursor.Replace('_', '/')));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] 200 single character edits of valid cursors and 50 cursors of "
        + "another type, seed 74: all 250 are refused")]
    public async Task The_seeded_edits()
    {
        var source = Source();
        var valid = new List<string>();
        var foreign = new List<string>();
        for (var i = 0; i < 50; i++)
        {
            valid.Add((await Publish(source)).Cursor);
            foreign.Add((await Publish(source, "parcels")).Cursor);
        }

        var random = new Random(74);
        var edits = Enumerable.Range(0, 200).Select(_ => Edited(valid[random.Next(valid.Count)], random));
        var (ran, refused) = (0, 0);
        foreach (var cursor in edits.Concat(foreign).ToArray())
        {
            ran++;
            if (await Record.ExceptionAsync(() => Read(source, cursor)) is McpEventRefusedException) refused++;
        }

        output.WriteLine($"edits run: {ran}, refused: {refused}");
        Assert.Equal((250, 250), (ran, refused));
    }

    private static string Edited(string cursor, Random random)
    {
        var at = random.Next(cursor.Length);
        var others = Alphabet.Replace(cursor[at].ToString(), "");
        return cursor[..at] + others[random.Next(others.Length)] + cursor[(at + 1)..];
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC4] the tag is the first 16 bytes of HMAC-SHA256 that openssl "
        + "computes over the label, a zero byte, the name length, the name and the position")]
    public async Task The_tag_is_the_openssl_one()
    {
        var source = Source(random: new EventSourceRandom(0x100));

        var cursor = await From(source);

        var bytes = Base64Url.DecodeFromChars(cursor);
        Assert.Equal("98A6ADBE7753C93BD472DCB18014D11B", Convert.ToHexString(bytes[^16..]));
        Assert.Equal("00066F72646572730000000000000100", Convert.ToHexString(bytes[..^16]));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165 AC7] two readers of one source read the same")]
    public async Task Two_readers_read_the_same()
    {
        var source = Source();
        var first = await From(source);
        await Publish(source, id: "one");

        var one = await Read(source, first);
        var two = await Read(source, first);

        Assert.Equal(Ids(one), Ids(two));
        Assert.Equal(one.Cursor, two.Cursor);
    }
}
