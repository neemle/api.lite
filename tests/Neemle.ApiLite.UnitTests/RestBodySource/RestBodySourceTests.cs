using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-271 AC3: bytes that are not from a request are accepted, refused and listed as REST does it. Every row states a
// part of the answer, so that the two cannot agree on a wrong one.
[Trait("Layer", "Unit")]
public sealed class RestBodySourceTests
{
    private const string Good =
        """{"name":"ab","count":1,"step":2,"tone":1,"lines":[{"sku":"s"}],"bag":{"a":"x","b":2}}""";

    private const string Invalid = "error:invalid JSON body";

    private static async Task Same(bool list, bool stj, (string Action, byte[] Body) sent, string part)
    {
        var runs = RestBodyRuns.For(list, stj);

        var rest = await runs.OverRest(sent.Action, sent.Body);

        Assert.Contains(part, rest, Ordinal);
        Assert.Equal(rest, await runs.OverBytesOnly(sent.Action, sent.Body));
    }

    // The row in both error modes: first as the first mode answers it, listed as list mode does.
    private static async Task Both(string action, string body, string first, string listed, bool stj = false)
    {
        await Same(false, stj, (action, RestBodyRuns.Utf8(body)), first);
        await Same(true, stj, (action, RestBodyRuns.Utf8(body)), listed);
    }

    [Theory(DisplayName = "[APIL-271] AC3 a body from bytes is accepted as REST accepts it")]
    [InlineData("Make", Good, "ok:{\"Name\":\"ab\"")]
    [InlineData("Make", "\uFEFF" + Good, "ok:")]
    [InlineData("Keep", """{"title":"t","lines":[{"sku":"s"}]}""", "ok:{\"Title\":\"t\"")]
    [InlineData("Free", "{}", "ok:{\"Text\":null}")]
    [InlineData("Spot", """{"x":3}""", "ok:{\"X\":3}")]
    [InlineData("Maybe", """{"x":3}""", "ok:{\"X\":3}")]
    public Task A_body_is_accepted_alike(string action, string body, string part) => Both(action, body, part, part);

    [Theory(DisplayName = "[APIL-271] AC3 what the codec refuses from a request it refuses from bytes")]
    [InlineData("Make", "")]
    [InlineData("Make", "{")]
    [InlineData("Make", """{"name":"ab","name":"cd","count":1,"step":2,"tone":1}""")]
    [InlineData("Make", """{"name":"ab","count":"x","step":2,"tone":1}""")]
    [InlineData("Make", """{"name":"ab","count":1,"step":2,"tone":7}""")]
    [InlineData("Make", """{"name":"\ud800","count":1}""")]
    [InlineData("Free", """{"text":1}""")]
    [InlineData("Free", """{"text":"a","more":1e999}""")]
    [InlineData("Spot", "null")]
    public Task The_codecs_refusal_is_the_same(string action, string body) => Both(action, body, Invalid, Invalid);

    [Theory(DisplayName = "[APIL-271] AC3 a JSON null where a body is required is refused alike")]
    [InlineData("Make")]
    [InlineData("Free")]
    [InlineData("Maybe")]
    public Task A_null_body_is_refused_alike(string action) =>
        Both(action, "null", "error:request body required", "error:request body required");

    [Theory(DisplayName = "[APIL-271] AC3 a required member left out or null is found in bytes as in a request, one "
                          + "text in the first mode and entries in list mode")]
    [InlineData("Make", """{"name":"ab"}""", "count is required")]
    [InlineData("Make", """{"name":"ab","count":1,"step":2,"tone":1,"lines":[{}]}""", "lines[0].sku is required")]
    [InlineData("Make", """{"name":"ab","count":"x","step":2,"tone":1,"lines":null}""", "lines must not be null")]
    [InlineData("Keep", "{}", "title is required")]
    [InlineData("Keep", """{"title":"t","note":null}""", "note must not be null")]
    [InlineData("Keep", """{"title":null,"note":null}""", "title must not be null")]
    [InlineData("Keep", """{"title":"t","lines":[null]}""", "lines[0] must not be null")]
    public Task A_missing_member_is_answered_alike(string action, string body, string text) =>
        Both(action, body, "error:" + text, "|required|" + text);

    [Theory(DisplayName = "[APIL-271] AC3 a broken rule and a [Check] refuse bytes as they refuse a request, and list "
                          + "mode holds every error")]
    [InlineData("""{"count":1}""", "error:", "entries:name|")]
    [InlineData("""{"name":"abcd","count":1}""", "error:", "entries:name|")]
    [InlineData("""{"name":"ab","count":1,"step":1}""", "error:", "entries:step|")]
    [InlineData("""{"name":"abcd","step":1}""", "error:", "count|required|count is required")]
    [InlineData("""{"name":"abcd","count":1,"step":1,"lines":[null,null]}""", "error:", ";lines[1]|required|")]
    public Task A_rule_refuses_alike(string body, string first, string listed) => Both("Make", body, first, listed);

    [Theory(DisplayName = "[APIL-271] AC3 a configured map refuses bytes with the text it refuses a request with, "
                          + "before the rules")]
    [InlineData("""{"name":"ab","count":1,"bag":{"a":[1]}}""")]
    [InlineData("""{"name":"abcd","count":1,"step":1,"bag":{"a":{"b":1}}}""")]
    public Task A_configured_map_refuses_alike(string body) => Both("Make", body, "bag.a", "bag.a");

    [Theory(DisplayName = "[APIL-271] AC3 bytes that are no UTF-8 are refused alike")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bytes_that_are_no_text_are_refused_alike(bool list)
    {
        byte[] body = [.. "{\"text\":\""u8, 0xC3, 0x28, .. "\"}"u8];

        await Same(list, false, ("Free", body), Invalid);
        await Same(list, true, ("Free", body), Invalid);
    }

    [Theory(DisplayName = "[SEC][APIL-271] AC3 a list cut at the cap is the same list, told as truncated")]
    [InlineData("Make", """{"name":"abcd","count":1,"lines":[""")]
    [InlineData("Keep", """{"title":"t","lines":[""")]
    public async Task A_long_list_is_cut_alike(string action, string opening)
    {
        var body = opening + string.Join(",", Enumerable.Repeat("null", ValidationErrorSink.Cap + 20)) + "]}";

        await Same(true, false, (action, RestBodyRuns.Utf8(body)), ";truncated");
    }

    [Theory(DisplayName = "[APIL-271] AC2 AC3 with a JSON context bytes are read as a request is")]
    [InlineData("Make", Good, "ok:", "ok:")]
    [InlineData("Make", "\uFEFF" + Good, "ok:", "ok:")]
    [InlineData("Make", """{"name":"ab"}""", "count is required", "count|required|")]
    [InlineData("Make", """{"name":"ab","count":1,"step":2,"tone":7}""", Invalid, Invalid)]
    [InlineData("Make", """{"name":"ab","count":1,"bag":{"a":[1]}}""", "bag.a", "bag.a")]
    [InlineData("Keep", "{}", "error:", "entries:")]
    [InlineData("Keep", """{"title":"t","note":null}""", "must not be null", "|required|")]
    [InlineData("Free", "{", Invalid, Invalid)]
    [InlineData("Free", """{"text":"a","more":1e999}""", Invalid, Invalid)]
    [InlineData("Maybe", "null", "error:request body required", "error:request body required")]
    public Task A_context_reads_bytes_alike(string action, string body, string first, string listed) =>
        Both(action, body, first, listed, stj: true);

    [Theory(DisplayName = "[APIL-271] AC3 a context that matches names without case finds no required member missing "
                          + "in bytes that spell it in another case, as in a request")]
    [InlineData("Make", """{"NAME":"ab","COUNT":1,"STEP":2,"TONE":1}""")]
    [InlineData("Keep", """{"TITLE":"t"}""")]
    public Task Names_are_matched_without_case_as_in_a_request(string action, string body) =>
        Both(action, body, "ok:", "ok:", stj: true);
}
