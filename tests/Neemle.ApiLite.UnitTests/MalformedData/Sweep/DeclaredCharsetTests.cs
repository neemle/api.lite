using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredCharsetTests
{
    private sealed record Word(string? Text);

    static DeclaredCharsetTests() =>
        JsonCodec<Word>.Register(
            (writer, value) => writer.WriteStringValue(value.Text),
            (ref Utf8JsonReader reader, JsonLiteReadOptions options) => new Word(reader.GetString()));

    private static HttpRequest Request(byte[] body, string contentType)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = contentType;
        request.Body = new MemoryStream(body);
        return request;
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path reads a body in its declared charset")]
    [InlineData("application/json; charset=utf-8", "utf-8")]
    [InlineData("application/json; charset=\"utf-8\"", "utf-8")]
    [InlineData("application/json; charset=utf8", "utf-8")]
    [InlineData("application/json; charset=utf-16", "utf-16")]
    [InlineData("application/json; charset=utf-32", "utf-32")]
    [InlineData("application/json; charset=iso-8859-1", "iso-8859-1")]
    public async Task A_declared_charset_is_honoured(string contentType, string charset)
    {
        var encoding = Encoding.GetEncoding(charset);

        var read = await JsonLiteHttp.ReadBodyAsync<Word>(Request(encoding.GetBytes("\"é\""), contentType));

        Assert.Equal("é", read.Text);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path refuses a charset it cannot read and bytes that "
                          + "are not valid in the declared one")]
    [InlineData("application/json; charset=bogus", new byte[] { 0x22, 0x61, 0x22 })]
    [InlineData("application/json; charset=utf-7", new byte[] { 0x22, 0x61, 0x22 })]
    [InlineData("application/json; charset=us-ascii", new byte[] { 0x22, 0xC3, 0xA9, 0x22 })]
    [InlineData("application/json; charset=utf-16", new byte[] { 0x22, 0x00, 0x00, 0xD8, 0x22, 0x00 })]
    public Task An_unreadable_charset_is_refused(string contentType, byte[] body) =>
        Assert.ThrowsAnyAsync<JsonException>(() => JsonLiteHttp.ReadBodyAsync<Word>(Request(body, contentType)));
}
