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
    [MemberData(nameof(CharsetRows.Declared), MemberType = typeof(CharsetRows))]
    public Task A_declared_charset_is_read(string charset)
    {
        var encoding = Encoding.GetEncoding(charset);
        byte[] body = [.. encoding.GetPreamble(), .. encoding.GetBytes("{\"a\":\"é\"}")];

        return Accepted(body, CharsetRows.Json(charset));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC14] a lone surrogate, a number that is not finite, a second value or "
                          + "nothing at all is refused")]
    [InlineData("{\"a\":\"\\ud800\"}")]
    [InlineData("{\"\\ud800\":1}")]
    [InlineData("{\"a\":[1e999]}")]
    [InlineData("{} {}")]
    [InlineData("{")]
    [InlineData("{\"wide\":1,\"wide\":2}")]
    [InlineData("{\"WIDE\":1,\"wide\":2}")]
    [InlineData("{\"next\":{\"note\":\"a\",\"note\":\"b\"}}")]
    [InlineData("{\"keyed\":{\"a\":1,\"a\":2}}")]
    [InlineData("{\"other\":[{\"x\":1,\"x\":2}]}")]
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
    [InlineData("{\"keyed\":{\"a\":1,\"A\":2},\"other\":{\"x\":1,\"X\":2}}")]
    public Task A_value_in_range_is_accepted(string body) =>
        Accepted(Encoding.UTF8.GetBytes(body), "application/json");

    [Theory(DisplayName = "[SEC][APIL-208 AC14] bytes not valid in the declared charset are refused")]
    [MemberData(nameof(CharsetRows.Undecodable), MemberType = typeof(CharsetRows))]
    public Task Bytes_outside_the_charset_are_refused(string charset, byte[] body) =>
        Refused(body, CharsetRows.Json(charset));

    [Fact(DisplayName = "[SEC][APIL-208 AC14] bytes that are not UTF-8 are refused when no charset is declared")]
    public Task Bytes_that_are_not_utf8_are_refused() => Refused([0x22, 0xC3, 0x28, 0x22], "application/json");

    [Theory(DisplayName = "[SEC][APIL-208 AC14] a charset the runtime does not know is told apart")]
    [InlineData(null, true)]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-16", true)]
    [InlineData("application/json; charset=\"utf-8\"", true)]
    [InlineData("application/json; charset=\"utf8\"", false)]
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

    [Fact(DisplayName = "[APIL-208 AC14] a body with no content type to unquote is accepted")]
    public async Task A_body_without_a_content_type_is_checked()
    {
        var request = Request("{}"u8.ToArray(), null);

        await ContextJsonBody.CheckAsync(request, Body);

        Assert.Null(request.ContentType);
    }

    [Fact(DisplayName = "[SEC][APIL-208 AC14] a body deeper than the context reads is refused before its levels are "
                        + "walked")]
    public async Task A_body_too_deep_for_the_context_is_refused_early()
    {
        var request = Request(
            Encoding.ASCII.GetBytes(new string('[', 1_000_000) + new string(']', 1_000_000)), "application/json");
        var before = GC.GetAllocatedBytesForCurrentThread();

        var check = ContextJsonBody.CheckAsync(request, Body);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        await Assert.ThrowsAnyAsync<JsonException>(() => check);
        Assert.True(allocated < 16_000_000, allocated.ToString());
    }

    [Fact(DisplayName = "[APIL-208 AC14] a quoted charset is unquoted for the reader that follows the check")]
    public async Task A_quoted_charset_is_unquoted()
    {
        var request = Request(Encoding.Unicode.GetBytes("{}"), "application/json; charset=\"utf-16\"");

        await ContextJsonBody.CheckAsync(request, Body);

        Assert.Equal("application/json; charset=utf-16", request.ContentType);
    }
}
