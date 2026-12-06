using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse and parameter pollution on a body an action reads itself (ConfiguredMapBody.ReadAsync):
// every body that is not an admitted container is a status the action answers in its own words, never an exception,
// and a refused or unreadable body carries no value the action could store.
[Trait("Layer", "Unit")]
public sealed class SecConfiguredMapBodyTests
{
    private static readonly string Deep = new string('[', 100) + new string(']', 100);

    public static TheoryData<string, ConfiguredMapBodyStatus> Statuses => new()
    {
        { """{"fields":{"a":1,"b":"x","c":true,"d":null}}""", ConfiguredMapBodyStatus.Supplied },
        { """{"name":"n"}""", ConfiguredMapBodyStatus.Absent },
        { """{"fields":null}""", ConfiguredMapBodyStatus.Absent },
        { "", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":{"a":""", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":{"a":1},}""", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":""" + Deep + "}", ConfiguredMapBodyStatus.Unreadable },
        { "[1]", ConfiguredMapBodyStatus.NotAnObject },
        { "42", ConfiguredMapBodyStatus.NotAnObject },
        { """{"fields":{"a":["x"]}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":{"a":{"b":1}}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":{"a":1,"a":2}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":[1]}""", ConfiguredMapBodyStatus.Refused },
    };

    [Theory(DisplayName = "[SEC][UC-013] a body that is malformed, not an object, or carries a non-scalar, repeated or "
                          + "mistyped container is a status the action answers: nothing throws, and only an admitted "
                          + "container is Supplied")]
    [MemberData(nameof(Statuses))]
    public async Task Each_body_is_a_status_and_only_an_admitted_container_is_supplied(
        string body, ConfiguredMapBodyStatus expected)
    {
        var read = await ConfiguredMapBody.ReadAsync(Request(Encoding.UTF8.GetBytes(body)), "fields", false, false);

        Assert.Equal(expected, read.Status);
        Assert.Equal(expected == ConfiguredMapBodyStatus.Supplied, read.Value is not null);
        Assert.Equal(expected == ConfiguredMapBodyStatus.Refused, read.Refusal is not null);
    }

    [Fact(DisplayName = "[SEC][UC-013] a body that is not valid UTF-8 is Unreadable, not an exception, whether the bad "
                        + "bytes are in a value or in a key")]
    public async Task A_body_that_is_not_utf8_is_unreadable()
    {
        var valueHead = Encoding.ASCII.GetBytes("{\"fields\":{\"a\":\"x");
        byte[] inValue = [.. valueHead, 0xC3, 0x28, (byte)'"', (byte)'}', (byte)'}'];
        byte[] inKey = [.. Encoding.ASCII.GetBytes("{\"fields\":{\"a"), 0xFF, .. Encoding.ASCII.GetBytes("\":1}}")];

        var value = await ConfiguredMapBody.ReadAsync(Request(inValue), "fields", false, false);
        var key = await ConfiguredMapBody.ReadAsync(Request(inKey), "fields", false, false);

        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, value.Status);
        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, key.Status);
    }

    private static readonly string U = "\\" + "u";

    private static string Body(string key) => "{\"fields\":{\"" + key + "\":1}}";

    public static TheoryData<string> BadEscapes => new()
    {
        Body("a" + U + "00zz"),
        Body("a" + U + "12"),
        Body("a\\q"),
        "{\"fields\":{\"a\\",
    };

    [Theory(DisplayName = "[SEC][UC-013] a key with a malformed escape (bad hex, a short unicode escape, an unknown "
                          + "escape, a dangling backslash) is Unreadable, not an exception")]
    [MemberData(nameof(BadEscapes))]
    public async Task A_malformed_escape_is_unreadable(string body)
    {
        var read = await ConfiguredMapBody.ReadAsync(Request(Encoding.UTF8.GetBytes(body)), "fields", false, false);

        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, read.Status);
    }

    public static TheoryData<string> LoneSurrogates => new()
    {
        Body("a" + U + "d800"),
        Body("a" + U + "dc00"),
        Body(U + "d800" + U + "d800"),
    };

    [Theory(DisplayName = "[SEC][UC-013] a lone surrogate escape in a key never throws: the body is Unreadable, or "
                          + "every key of the map is valid UTF-16")]
    [MemberData(nameof(LoneSurrogates))]
    public async Task A_lone_surrogate_escape_is_not_an_exception(string body)
    {
        var read = await ConfiguredMapBody.ReadAsync(Request(Encoding.UTF8.GetBytes(body)), "fields", false, false);

        if (read.Status == ConfiguredMapBodyStatus.Supplied)
            foreach (var key in read.Value!.Keys) _ = new UTF8Encoding(false, true).GetBytes(key);
        else
            Assert.Equal(ConfiguredMapBodyStatus.Unreadable, read.Status);
    }

    [Theory(DisplayName = "[SEC][UC-013] one byte order mark is skipped; a second one, or invalid UTF-8 after the "
                          + "first, is Unreadable")]
    [InlineData(0, ConfiguredMapBodyStatus.Supplied)]
    [InlineData(1, ConfiguredMapBodyStatus.Unreadable)]
    [InlineData(2, ConfiguredMapBodyStatus.Unreadable)]
    public async Task A_byte_order_mark_is_skipped_once(int variant, ConfiguredMapBodyStatus expected)
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] valid = Encoding.UTF8.GetBytes(Body("a"));
        byte[] bad = [.. Encoding.ASCII.GetBytes("{\"fields\":{\"a"), 0xC3, 0x28, .. Encoding.ASCII.GetBytes("\":1}}")];
        byte[] body = variant switch
        {
            0 => [.. bom, .. valid],
            1 => [.. bom, .. bom, .. valid],
            _ => [.. bom, .. bad],
        };

        var read = await ConfiguredMapBody.ReadAsync(Request(body), "fields", false, false);

        Assert.Equal(expected, read.Status);
    }

    [Theory(DisplayName = "[SEC][UC-013] a body that arrives in pieces on a stream that cannot seek, a multibyte "
                          + "character split across reads included, is read whole")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_fragmented_body_is_read_whole(int chunk)
    {
        var key = "é日本" + char.ConvertFromUtf32(0x1F600);
        var stream = new SecFragmentedStream(Encoding.UTF8.GetBytes(Body(key)), chunk);

        var read = await ConfiguredMapBody.ReadAsync(Request(stream), "fields", false, false);

        Assert.Equal(ConfiguredMapBodyStatus.Supplied, read.Status);
        Assert.Equal(key, Assert.Single(read.Value!.Keys));
    }

    [Theory(DisplayName = "[SEC][UC-013] the server's body-size refusal propagates early or after part of the body "
                          + "was read: it is not turned into a status")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_servers_body_limit_exception_propagates_early_or_late(bool late)
    {
        var head = late ? Encoding.UTF8.GetBytes("{\"fields\":{") : null;

        await Assert.ThrowsAsync<BadHttpRequestException>(
            () => ConfiguredMapBody.ReadAsync(Request(new SecLimitedStream(head)), "fields", false, false));
    }

    private static HttpRequest Request(byte[] body) => Request(new MemoryStream(body));

    private static HttpRequest Request(Stream body)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = body;
        return ctx.Request;
    }
}
