using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ContextJsonBodyTests
{
    public sealed record Shape(
        float Narrow, double Wide, float? Maybe, List<float> Many, Dictionary<string, float> Keyed, Shape? Next,
        string Note, [property: JsonIgnore] float Skipped,
        [property: JsonConverter(typeof(JsonStringEnumConverter))] DayOfWeek Day);

    private static readonly JsonTypeInfo Body =
        new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }
            .GetTypeInfo(typeof(Shape));

    internal static HttpRequest Request(byte[] body, string? contentType)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = contentType;
        request.Body = new MemoryStream(body);
        return request;
    }

    private static async Task Accepted(byte[] body, string contentType)
    {
        var request = Request(body, contentType);

        await ContextJsonBody.CheckAsync(request, Body);

        Assert.Equal(0, request.Body.Position);
        Assert.Equal(body, ((MemoryStream)request.Body).ToArray());
    }

    private static Task Refused(byte[] body, string contentType) =>
        Assert.ThrowsAnyAsync<JsonException>(() => ContextJsonBody.CheckAsync(Request(body, contentType), Body));

    [Theory(DisplayName = "[APIL-208 AC14] a valid body is accepted and left as it was sent")]
    [InlineData("{\"a\":[1.5,\"é\",true,null]}")]
    [InlineData("\uFEFF{\"a\":1}")]
    [InlineData("{/* c */\"a\":1,}")]
    public Task A_valid_body_is_left_as_sent(string body) =>
        Accepted(Encoding.UTF8.GetBytes(body), "application/json");

    [Theory(DisplayName = "[APIL-208 AC14] a valid body in a declared charset is accepted")]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    public Task A_declared_charset_is_read(string charset)
    {
        var encoding = Encoding.GetEncoding(charset);
        byte[] body = [.. encoding.GetPreamble(), .. encoding.GetBytes("{\"a\":\"é\"}")];

        return Accepted(body, "application/json; charset=" + charset);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC14] a lone surrogate, a number that is not finite, a second value or "
                          + "nothing at all is refused")]
    [InlineData("{\"a\":\"\\ud800\"}")]
    [InlineData("{\"\\ud800\":1}")]
    [InlineData("{\"a\":[1e999]}")]
    [InlineData("{} {}")]
    [InlineData("{")]
    public Task A_bad_body_is_refused(string body) => Refused(Encoding.UTF8.GetBytes(body), "application/json");

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a value that overflows the float or double member it is for is "
                          + "refused, at any depth and as a numeric string")]
    [InlineData("{\"narrow\":1e39}")]
    [InlineData("{\"NARROW\":\"1e39\"}")]
    [InlineData("{\"wide\":\"Infinity\"}")]
    [InlineData("{\"maybe\":\"NaN\"}")]
    [InlineData("{\"many\":[1,1e39]}")]
    [InlineData("{\"keyed\":{\"a\":1e39}}")]
    [InlineData("{\"next\":{\"next\":{\"narrow\":1e39}}}")]
    public Task An_overflow_of_a_member_is_refused(string body) =>
        Refused(Encoding.UTF8.GetBytes(body), "application/json");

    [Theory(DisplayName = "[APIL-208 AC15] a value in range, or one for another kind of member, is accepted")]
    [InlineData("{\"wide\":1e39,\"note\":\"NaN\"}")]
    [InlineData("{\"narrow\":3.4e38,\"maybe\":null,\"other\":1e39}")]
    [InlineData("{\"narrow\":\"x\",\"many\":7,\"keyed\":[],\"next\":1,\"wide\":true}")]
    [InlineData("{\"skipped\":1e39,\"day\":1e39,\"other\":[{\"x\":1.5}]}")]
    public Task A_value_in_range_is_accepted(string body) =>
        Accepted(Encoding.UTF8.GetBytes(body), "application/json");

    [Theory(DisplayName = "[SEC][APIL-208 AC14] bytes not valid in the declared charset are refused")]
    [InlineData("application/json", new byte[] { 0x22, 0xC3, 0x28, 0x22 })]
    [InlineData("application/json; charset=us-ascii", new byte[] { 0x22, 0xC3, 0xA9, 0x22 })]
    [InlineData("application/json; charset=utf-16", new byte[] { 0x22, 0x00, 0x00, 0xD8, 0x22, 0x00 })]
    public Task Bytes_outside_the_charset_are_refused(string contentType, byte[] body) => Refused(body, contentType);

    [Theory(DisplayName = "[SEC][APIL-208 AC14] a charset the runtime does not know is told apart")]
    [InlineData(null, true)]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-16", true)]
    [InlineData("application/json; charset=bogus", false)]
    [InlineData("application/json; charset=\"\"", false)]
    [InlineData("application/json; charset=utf-7", false)]
    [InlineData("application/json; charset=unicode-1-1-utf-7", false)]
    [InlineData("application/json; charset=x-unicode-2-0-utf-7", false)]
    [InlineData("application/json; charset=csUnicode11UTF7", false)]
    public void An_unknown_charset_is_told_apart(string? contentType, bool known) =>
        Assert.Equal(known, ContextJsonBody.HasKnownCharset(Request([], contentType)));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the default JSON path also takes a quoted charset and 'utf8'")]
    [InlineData(null, true)]
    [InlineData("application/json; charset=utf8", true)]
    [InlineData("application/json; charset=\"utf-8\"", true)]
    [InlineData("application/json; charset=bogus", false)]
    [InlineData("application/json; charset=\"\"", false)]
    public void A_readable_charset_is_told_apart(string? contentType, bool readable) =>
        Assert.Equal(readable, ContextJsonBody.HasReadableCharset(Request([], contentType)));
}
