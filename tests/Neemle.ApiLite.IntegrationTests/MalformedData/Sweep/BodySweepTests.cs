using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class BodySweepTests(SweepHost sweep)
{
    private const string Path = "/api/v1/sweep/doc";
    private const string Invalid = """{"error":"invalid JSON body"}""";
    private const string Valid =
        """{"name":"é","due":"2026-12-01","wide":1e39,"""
        + """ "narrow":1.5,"loose":1,"part":{"label":"a"},"byNarrow":{"a":2},"wides":[1],"narrows":[3.4e38],"""
        + " \"owner\":\"" + SweepHost.Id + "\"}";

    private static readonly string[] Modes = ["jsonlite", "stj"];

    private static readonly string Deep = new string('[', 2000) + new string(']', 2000);

    private static readonly string[] Malformed =
    [
        "{", "", "[]", """{"name":"a"} {}""", """{"count":"x"}""", """{"count":3000000000}""",
        """{"owner":"x"}""", """{"due":"x"}""", """{"at":"x"}""", """{"wides":{}}""",
        """{"name":"\ud800"}""", """{"loose":"\ud800"}""", """{"loose":{"\ud800":1}}""",
        """{"loose":[["\udc00"]]}""", """{"any":"\ud800"}""", """{"any":{"a":["\ud800"]}}""",
        """{"part":{"label":"\ud800"}}""", """{"parts":[{"label":"\ud800"}]}""",
        "{\"loose\":" + Deep + "}", "{\"any\":" + Deep + "}", """{"wide":1e999}""", """{"wide":-1e999}""",
        """{"narrow":1e39}""", """{"maybeWide":1e999}""", """{"maybeNarrow":1e39}""", """{"wides":[1,1e999]}""",
        """{"narrows":[1e39]}""", """{"byWide":{"a":1e999}}""", """{"byNarrow":{"a":1e39}}""",
        """{"wide":"Infinity"}""", """{"narrow":"NaN"}""", """{"fields":{"a":"\ud800"}}""",
    ];

    private static readonly string[] RepeatedMembers =
    [
        """{"name":"a","name":"b"}""", """{"na\u006de":"a","name":"b"}""", """{"part":{"label":"a","label":"b"}}""",
        """{"parts":[{"label":"a","label":"b"}]}""", """{"loose":{"a":1,"a":2}}""", """{"loose":[[{"a":1,"a":2}]]}""",
        """{"any":{"a":1,"a":2}}""", """{"byWide":{"a":1,"a":2}}""", """{"extra":1,"extra":2}""",
        """{"extra":{"a":1,"a":2}}""", """{"fields":{"a":1,"a":null}}""",
    ];

    private static readonly string[] NamesAndFields =
    [
        """{"\ud800":1}""", """{"name\ud800":1}""", """{"part":{"\ud800":1}}""", """{"fields":{"\ud800":1}}""",
        """{"fields":{"a":{"b":{}}}}""", """{"fields":{"a":[1]}}""", """{"fields":{"a":1e999}}""",
        """{"fields":[1]}""",
    ];

    private static TheoryData<string, string> PerMode(string[] bodies)
    {
        var rows = new TheoryData<string, string>();
        foreach (var mode in Modes)
        foreach (var body in bodies) rows.Add(mode, body);
        return rows;
    }

    public static TheoryData<string, string> MalformedRows() => PerMode(Malformed);

    public static TheoryData<string, string, bool> DeclaredCharsets()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach (var mode in Modes)
        {
            foreach (var charset in CharsetRows.Names) rows.Add(mode, charset, false);
            rows.Add(mode, "utf-16", true);
        }

        return rows;
    }

    public static TheoryData<string, string> NameAndFieldRows() => PerMode(NamesAndFields);

    public static TheoryData<string, string> RepeatedMemberRows() => PerMode(RepeatedMembers);

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a member sent twice, at any depth, answers 400 invalid JSON body "
                          + "under both JSON modes")]
    [MemberData(nameof(RepeatedMemberRows))]
    public async Task A_repeated_member_is_refused(string mode, string body) =>
        Refused(await Post(mode, SweepHost.Utf8(body)));

    [Fact(DisplayName = "[SEC][APIL-208 AC15] under a context that matches names without case, two spellings of one "
                        + "name are the same member sent twice")]
    public async Task A_member_repeated_in_another_case_is_refused() =>
        Refused(await Post("stj", SweepHost.Utf8("""{"name":"a","Name":"b"}""")));

    [Theory(DisplayName = "[APIL-208 AC15] dictionary keys that differ only in case are two keys")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task Keys_that_differ_in_case_are_accepted(string mode)
    {
        var body = Valid.Replace("\"byNarrow\":{\"a\":2}", "\"byNarrow\":{\"a\":2,\"A\":3}");

        var answer = await Post(mode, SweepHost.Utf8(body));

        Assert.Equal((200, true), (answer.Status, answer.Ran));
    }

    private async Task<SweepHost.Answer> Post(string mode, byte[] body, string type = "application/json") =>
        await (await sweep.Rest(mode)).Post(Path, body, type);

    private static void Refused(SweepHost.Answer answer, string body = Invalid) =>
        SweepHost.AssertRefused(answer, body);

    [Theory(DisplayName = "[SEC][APIL-208 AC14][APIL-208 AC15] a malformed body answers 400 invalid JSON body under "
                          + "both JSON modes, and the action does not run")]
    [MemberData(nameof(MalformedRows))]
    public async Task A_malformed_body_is_refused(string mode, string body) =>
        Refused(await Post(mode, SweepHost.Utf8(body)));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a bad member name or configured-field value answers 400")]
    [MemberData(nameof(NameAndFieldRows))]
    public async Task A_bad_name_or_field_is_refused(string mode, string body)
    {
        var answer = await Post(mode, SweepHost.Utf8(body));

        Assert.Equal((400, false), (answer.Status, answer.Ran));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC14] bytes that are not UTF-8 answer 400 wherever they are")]
    [InlineData("jsonlite", "name")]
    [InlineData("jsonlite", "loose")]
    [InlineData("stj", "name")]
    [InlineData("stj", "loose")]
    [InlineData("stj", "extra")]
    public async Task Bytes_that_are_not_utf8_are_refused(string mode, string member) =>
        Refused(await Post(mode, [.. SweepHost.Utf8("{\"" + member + "\":\""), 0xC3, 0x28, .. "\"}"u8]));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a null element in a [Valid] collection answers 400 naming it")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task A_null_element_is_refused(string mode)
    {
        var answer = await Post(mode, SweepHost.Utf8("""{"parts":[{"label":"a"},null]}"""));

        Assert.Equal((400, false), (answer.Status, answer.Ran));
        Assert.Contains("parts[1]", answer.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] an oversized body stays 413 under both JSON modes")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public async Task An_oversized_body_stays_413(string mode)
    {
        var request = SweepHost.Request(HttpMethod.Post, Path, new byte[31_000_000]);
        request.Headers.ExpectContinue = true;

        Assert.Equal(413, (await (await sweep.Rest(mode)).Send(request)).Status);
    }

    public static TheoryData<string, string> UnknownCharsets() => PerMode(
    [
        "application/json; charset=bogus", "application/json; charset=\"\"", "application/json; charset=utf-7",
        "application/json; charset=x-unicode-2-0-utf-7",
    ]);

    [Theory(DisplayName = "[SEC][APIL-208 AC14] a charset the runtime cannot read answers 400 request body must be "
                          + "JSON under both JSON modes")]
    [MemberData(nameof(UnknownCharsets))]
    public async Task An_unknown_charset_is_refused(string mode, string type) =>
        Refused(await Post(mode, SweepHost.Utf8(Valid), type), """{"error":"request body must be JSON"}""");

    [Theory(DisplayName = "[APIL-208 AC14] a valid body in a declared charset is still accepted")]
    [MemberData(nameof(DeclaredCharsets))]
    public async Task A_valid_declared_charset_is_accepted(string mode, string charset, bool preamble)
    {
        var encoding = Encoding.GetEncoding(charset);
        byte[] body = [.. preamble ? encoding.GetPreamble() : [], .. encoding.GetBytes(Valid)];

        await Reads(mode, body, charset);
    }

    public static TheoryData<string, string> QuotedCharsets() => PerMode(CharsetRows.Names);

    [Theory(DisplayName = "[APIL-208 AC14] a quoted charset is a valid one: it is unquoted and honoured under both "
                          + "JSON modes")]
    [MemberData(nameof(QuotedCharsets))]
    public Task A_quoted_charset_is_honoured(string mode, string charset) =>
        Reads(mode, Encoding.GetEncoding(charset).GetBytes(Valid), "\"" + charset + "\"");

    private async Task Reads(string mode, byte[] body, string declared)
    {
        var answer = await Post(mode, body, CharsetRows.Json(declared));

        Assert.Equal((200, true), (answer.Status, answer.Ran));
        Assert.Matches("é|\\\\u00[Ee]9", answer.Text);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC14] bytes or escapes not valid in the declared charset answer 400")]
    [InlineData("jsonlite", "us-ascii", new byte[] { 0xC3, 0xA9 })]
    [InlineData("jsonlite", "utf-16", new byte[] { 0x00, 0xD8 })]
    [InlineData("stj", "us-ascii", new byte[] { 0xC3, 0xA9 })]
    [InlineData("stj", "utf-16", new byte[] { 0x00, 0xD8 })]
    public async Task Bytes_not_valid_in_the_declared_charset_are_refused(string mode, string charset, byte[] bad)
    {
        var encoding = Encoding.GetEncoding(charset);
        byte[] body = [.. encoding.GetBytes("{\"name\":\""), .. bad, .. encoding.GetBytes("\"}")];

        Refused(await Post(mode, body, CharsetRows.Json(charset)));
    }
}
