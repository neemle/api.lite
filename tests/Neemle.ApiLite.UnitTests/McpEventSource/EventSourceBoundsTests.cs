using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.EventSourceRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventSourceBoundsTests
{
    private static string Sized(int bytes) => "{\"k\":\"" + new string('s', bytes - 8) + "\"}";

    private static string Nested(int levels) =>
        "{\"a\":" + new string('[', levels - 1) + new string(']', levels - 1) + "}";

    private static async Task<McpEventRefusedException> Refused(
        IMcpEventSource source, McpEventPublication publication) =>
        await Assert.ThrowsAsync<McpEventRefusedException>(async () => await source.PublishAsync(publication));

    private static async Task<(string, string)> ArgumentsRefused(
        IMcpEventSource source, JsonElement arguments)
    {
        var published = await Refused(source, new McpEventPublication("orders", Json("{}")) { Arguments = arguments });
        var read = await Assert.ThrowsAsync<McpEventRefusedException>(
            async () => await source.ReadAsync(new McpEventRead("orders") { Arguments = arguments }));
        Assert.Equal((published.Member, published.Message), (read.Member, read.Message));
        return (read.Member, read.Message);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] arguments of the byte bound are accepted; one byte more is "
        + "refused naming the bound and repeating nothing")]
    public async Task The_argument_bytes()
    {
        var source = Source();

        await Publish(source, arguments: Sized(8192));
        var refused = await ArgumentsRefused(source, Json(Sized(8193)));

        Assert.Equal(8192, Encoding.UTF8.GetByteCount(Sized(8192)));
        Assert.Equal(("arguments", "Invalid params: arguments is over 8192 bytes"), refused);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC6] arguments as deep as the bound are accepted; one level more "
        + "is refused")]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(64)]
    public async Task The_argument_depth(int bound)
    {
        var source = Source(o => o.EventArgumentsMaxDepth = bound);
        var deepest = bound == 1 ? "{\"a\":1}" : Nested(bound);
        var objects = string.Concat(Enumerable.Repeat("{\"a\":", bound + 1)) + "1" + new string('}', bound + 1);

        await Publish(source, arguments: deepest);
        var arrays = await ArgumentsRefused(source, Json(Nested(bound + 1), 128));
        var members = await ArgumentsRefused(source, Json(objects, 128));

        Assert.Equal(("arguments", $"Invalid params: arguments is nested over {bound} levels"), arrays);
        Assert.Equal(arrays, members);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] arguments nested 100000 deep are refused by the depth walk "
        + "without a stack overflow")]
    public async Task A_very_deep_argument_tree()
    {
        var source = Source(o => o.EventArgumentsMaxBytes = 1_000_000);

        var refused = await ArgumentsRefused(source, Json(Nested(100_000), 100_001));

        Assert.Equal(("arguments", "Invalid params: arguments is nested over 16 levels"), refused);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC6] arguments that are no object, hold a member name twice or "
        + "hold ill-formed text are refused")]
    [InlineData("1", "is not an object")]
    [InlineData("\"s\"", "is not an object")]
    [InlineData("[]", "is not an object")]
    [InlineData("{\"a\":1,\"a\":1}", "holds a member name twice")]
    [InlineData("{\"x\":[{\"a\":1,\"b\":2,\"\\u0061\":3}]}", "holds a member name twice")]
    [InlineData("{\"a\":\"\\ud800\"}", "is not well-formed text")]
    [InlineData("{\"\\udc00\":1}", "is not well-formed text")]
    public async Task The_refused_arguments(string arguments, string reason)
    {
        var refused = await ArgumentsRefused(Source(), Json(arguments));

        Assert.Equal(("arguments", $"Invalid params: arguments {reason}"), refused);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] a payload of the size bound is accepted; one byte more is "
        + "refused naming the type and repeating nothing")]
    public async Task The_payload_bytes()
    {
        var source = Source();

        await Publish(source, data: Sized(65536));
        var refused = await Refused(source, new McpEventPublication("orders", Json(Sized(65537))));

        Assert.Equal(
            ("data", "Invalid params: data of event type 'orders' is over 65536 bytes"),
            (refused.Member, refused.Message));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] the type a payload refusal names is cut to 64 code points")]
    public async Task The_named_type_is_cut()
    {
        var name = new string('n', 63) + "𝄞" + "tail";
        var source = Source(o => o.EventPayloadMaxBytes = 1);

        var refused = await Refused(source, new McpEventPublication(name, Json("{}")));

        Assert.Equal($"Invalid params: data of event type '{new string('n', 63)}𝄞' is over 1 bytes",
            refused.Message);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] a payload nested 64 deep is accepted and 65 deep refused; a "
        + "missing and an ill-formed one are refused; a null one is stored")]
    public async Task The_payload_shape()
    {
        var source = Source();
        var objects = string.Concat(Enumerable.Repeat("{\"a\":", 65)) + "1" + new string('}', 65);

        await Publish(source, data: new string('[', 64) + new string(']', 64));
        await Publish(source, data: "null");
        var deep = await Refused(source, new McpEventPublication("o", Json(objects, 128)));
        var bad = await Refused(source, new McpEventPublication("o", Json("[\"\\ud800\"]")));
        var none = await Refused(source, new McpEventPublication("o", default));

        Assert.Equal("Invalid params: data of event type 'o' is nested over 64 levels", deep.Message);
        Assert.Equal("Invalid params: data of event type 'o' is not well-formed text", bad.Message);
        Assert.Equal(("data", "Invalid params: data of event type 'o' is missing"), (none.Member, none.Message));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] markup and control characters are stored as written, and the "
        + "payload outlives the document it came from")]
    public async Task The_payload_is_stored_verbatim()
    {
        const string text = "{\"t\":\"<function_calls>\\u0007\\n</function_calls>\"}";
        var source = Source();
        var first = await From(source);
        using (var document = JsonDocument.Parse(text))
            await source.PublishAsync(new McpEventPublication("orders", document.RootElement));

        var batch = await Read(source, first);

        Assert.Equal(text, Assert.Single(batch.Events).Data.GetRawText());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] a published part of a larger value is copied: what the source "
        + "holds and answers shares no memory with the value the part came from")]
    public async Task A_part_of_a_value_is_copied()
    {
        var source = Source();
        var first = await From(source);
        var whole = Json("{\"pad\":\"" + new string('p', 4096) + "\",\"e\":{\"n\":1}}");
        var part = whole.GetProperty("e");

        var published = await source.PublishAsync(new McpEventPublication("orders", part));
        var held = Assert.Single((await Read(source, first)).Events);

        Assert.True(Shares(whole, part));
        Assert.False(Shares(whole, published.Data));
        Assert.False(Shares(whole, held.Data));
        Assert.Equal("{\"n\":1}", held.Data.GetRawText());
    }

    private static bool Shares(JsonElement one, JsonElement two) =>
        JsonMarshal.GetRawUtf8Value(one).Overlaps(JsonMarshal.GetRawUtf8Value(two));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC6] every kind of payload is kept as written, also one with the "
        + "comments and trailing commas its parser let through")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("-1.50e+3")]
    [InlineData("\"a\\u0041€\"")]
    [InlineData("[1, /* two */ 2,]")]
    [InlineData("{ \"a\" : 1, // one\n }")]
    public async Task Every_payload_is_kept_as_written(string text)
    {
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        };
        var source = Source();
        var first = await From(source);
        using var document = JsonDocument.Parse(text, options);

        await source.PublishAsync(new McpEventPublication("orders", document.RootElement));
        var held = Assert.Single((await Read(source, first)).Events);

        Assert.Equal(text, held.Data.GetRawText());
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-165 AC6] an event type name and an event id follow the registry name "
        + "rule: empty, over 128 characters, a control character or a lone surrogate is refused")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    [InlineData("a\u0001")]
    [InlineData("lone")]
    [InlineData("129")]
    public async Task The_name_rule(string? value)
    {
        var text = value switch { "129" => new string('n', 129), "lone" => "a" + (char)0xD800, _ => value! };
        var source = Source();

        var published = await Refused(source, new McpEventPublication(text, Json("{}")));
        var read = await Assert.ThrowsAsync<McpEventRefusedException>(async () => await Read(source, null, text));

        Assert.Equal(("name", "Invalid params: name"), (published.Member, published.Message));
        Assert.Equal(("name", "Invalid params: name"), (read.Member, read.Message));
        if (value is null) return;
        var id = await Refused(source, new McpEventPublication("orders", Json("{}")) { EventId = text });
        Assert.Equal(("eventId", "Invalid params: eventId"), (id.Member, id.Message));
    }

    [Fact(DisplayName = "[UC-045] [APIL-165] a 128 character name is accepted; the caller's event id is kept, also "
        + "when the same event is published twice")]
    public async Task The_kept_ids()
    {
        var source = Source();
        var name = new string('n', 128);
        var first = await From(source, name);

        await Publish(source, name, id: "up-1");
        await Publish(source, name, id: "up-1");

        Assert.Equal(["up-1", "up-1"], Ids(await Read(source, first, name)));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-165 AC6] the refusals come in the order name, arguments, maxEvents, "
        + "maxAge, cursor")]
    public async Task The_order_of_the_refusals()
    {
        var all = new McpEventRead("")
        {
            Arguments = Json("1"), MaxEvents = 0, MaxAge = TimeSpan.Zero, Cursor = "x",
        };
        var source = Source();
        McpEventRead[] reads =
        [
            all, all with { Name = "o" }, all with { Name = "o", Arguments = null },
            all with { Name = "o", Arguments = null, MaxEvents = null },
            all with { Name = "o", Arguments = null, MaxEvents = null, MaxAge = null },
        ];
        var members = new List<string>();
        foreach (var read in reads)
            members.Add((await Assert.ThrowsAsync<McpEventRefusedException>(
                async () => await source.ReadAsync(read))).Member);

        Assert.Equal(["name", "arguments", "maxEvents", "maxAgeMs", "cursor"], members);
    }
}
