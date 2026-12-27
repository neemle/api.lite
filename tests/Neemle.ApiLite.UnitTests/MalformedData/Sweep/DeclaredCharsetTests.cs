using System.Text;
using System.Text.Json;
using Neemle.JsonLite;
using Xunit;
using static Neemle.ApiLite.Tests.ContextJsonBodyTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredCharsetTests
{
    private sealed record Word(string? Text);

    static DeclaredCharsetTests() =>
        JsonCodec<Word>.Register(
            (writer, value) => writer.WriteStringValue(value.Text),
            (ref Utf8JsonReader reader, JsonLiteReadOptions options) => new Word(JsonElement.ParseValue(ref reader).ToString()));

    private static async Task Read(string declared, string charset)
    {
        var body = Encoding.GetEncoding(charset).GetBytes("\"é\"");

        var read = await JsonLiteHttp.ReadBodyAsync<Word>(Request(body, CharsetRows.Json(declared)));

        Assert.Equal("é", read.Text);
    }

    private static Task Refused(string charset, byte[] body) => Assert.ThrowsAnyAsync<JsonException>(
        () => JsonLiteHttp.ReadBodyAsync<Word>(Request(body, CharsetRows.Json(charset))));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path reads a body in its declared charset")]
    [MemberData(nameof(CharsetRows.Declared), MemberType = typeof(CharsetRows))]
    public Task A_declared_charset_is_honoured(string charset) => Read(charset, charset);

    [Theory(DisplayName = "[APIL-208 AC15] the default JSON path also reads a quoted charset, utf8 and utf-32")]
    [InlineData("\"utf-8\"", "utf-8")]
    [InlineData("utf8", "utf-8")]
    [InlineData("utf-32", "utf-32")]
    public Task Another_spelling_is_honoured(string declared, string charset) => Read(declared, charset);

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path refuses a charset it cannot read")]
    [InlineData("bogus")]
    [InlineData("utf-7")]
    public Task An_unknown_charset_is_refused(string charset) => Refused(charset, [0x22, 0x61, 0x22]);

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path refuses bytes that are not valid in the "
                          + "declared charset")]
    [MemberData(nameof(CharsetRows.Undecodable), MemberType = typeof(CharsetRows))]
    public Task Bytes_outside_the_charset_are_refused(string charset, byte[] body) => Refused(charset, body);

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path refuses a member sent twice, unreadable text "
                          + "and a number beyond range anywhere in the body")]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"x":[{"a":1,"\u0061":2}]}""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("""{"x":"\ud800"}""")]
    [InlineData("""{"x":{"y":["\udc00"]}}""")]
    [InlineData("""{"x":[1e999]}""")]
    [InlineData("""{"x":-1e999}""")]
    public Task A_faulty_body_is_refused(string body) => Refused("utf-8", Encoding.UTF8.GetBytes(body));

    [Fact(DisplayName = "[APIL-208 AC15] the default JSON path reads escaped text and the largest numbers")]
    public async Task A_sound_body_is_read()
    {
        const string body = """{"x":"\u00e9","n":1.7e308,"b":[true,null,{}]}""";

        var read = await JsonLiteHttp.ReadBodyAsync<Word>(Request(Encoding.UTF8.GetBytes(body), "application/json"));

        Assert.Equal(body, read.Text);
    }
}
