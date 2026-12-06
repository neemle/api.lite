using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the markup leak gate, with a value for every branch of the scan, the quotation
// mask and the refusal.
[Trait("Layer", "Unit")]
public sealed class RuntimeMarkupLeakGateTests
{
    private const string Ns = McpMarkupLeakGate.HarnessNamespace;

    private static readonly string[] None = [];

    private static readonly string[] Declared = ["notes", "title"];

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static string? Scan(string value) => McpMarkupLeakGate.Scan(value, Declared);

    [Theory(DisplayName = "an opening, attributed or closing wrapper element is found, with or without a prefix")]
    [InlineData("a <parameter> b", "<parameter>")]
    [InlineData("a <" + Ns + "parameter> b", "<" + Ns + "parameter>")]
    [InlineData("a <invoke name=\"x\"> b", "<invoke …>")]
    [InlineData("a <" + Ns + "invoke name=\"x\"> b", "<" + Ns + "invoke …>")]
    [InlineData("a </function_calls> b", "</function_calls>")]
    [InlineData("a </" + Ns + "function_calls> b", "</" + Ns + "function_calls>")]
    public void A_wrapper_element_is_found(string value, string token)
    {
        Assert.Equal(token, Scan(value));
        Assert.Equal(token, McpMarkupLeakGate.Scan(value, None));
    }

    [Fact(DisplayName = "a value with no angle bracket, or only plain markup, is clean")]
    public void Plain_text_is_clean()
    {
        Assert.Null(Scan(""));
        Assert.Null(Scan("a plain value"));
        Assert.Null(Scan("<b>bold</b> and <parameters> and <invokes>"));
        Assert.Null(Scan("<parameter"));
    }

    [Fact(DisplayName = "a declared closing tag with no opener before it is a leak, and one with an opener is not")]
    public void A_declared_closing_tag_needs_an_opener()
    {
        Assert.Equal("</notes>", Scan("tail</notes>"));
        Assert.Equal("</" + Ns + "notes>", Scan("tail</" + Ns + "notes>"));
        Assert.Null(Scan("<notes>body</notes>"));
        Assert.Null(Scan("<" + Ns + "notes>body</" + Ns + "notes>"));
        Assert.Null(Scan("<notes attr=\"1\">body</notes>"));
        Assert.Null(Scan("<notes\nattr>body</notes>"));
        Assert.Null(Scan("<notes\tattr>body</notes>"));
        Assert.Null(Scan("<notes\rattr>body</notes>"));
        Assert.Null(Scan("<notes/>body</notes>"));
        Assert.Equal("</notes>", Scan("<notesy>body</notes>"));
        Assert.Equal("</notes>", Scan("body</notes><notes>"));
        Assert.Null(Scan("<notes"));
        Assert.Equal("</notes>", Scan("</notes>"));
        Assert.Null(Scan("<notes>a</notes> and <notes>b</notes>"));
        Assert.Null(Scan("<notes>a</notes> and tail</notes>"));
        Assert.Null(McpMarkupLeakGate.Scan("tail</notes>", ["other"]));
    }

    [Fact(DisplayName = "markup inside an inline code span or a fenced block is quoted and clean")]
    public void Quoted_markup_is_clean()
    {
        Assert.Null(Scan("see `<parameter>` here"));
        Assert.Null(Scan("see ``</function_calls>`` here"));
        Assert.Null(Scan("```\n<parameter>\n```"));
        Assert.Null(Scan("~~~xml\n</invoke>\n~~~"));
        Assert.Null(Scan("   ```\n<parameter>\n   ```"));
        Assert.Null(Scan("```\n<parameter>"));
        Assert.Null(Scan("`<notes>` and `</notes>`"));
        Assert.Equal("</notes>", Scan("`<notes>` then </notes>"));
    }

    [Fact(DisplayName = "a fence that does not close, a short run, a deep indent and an open span do not quote")]
    public void Unquoted_markup_stays_a_leak()
    {
        Assert.Equal("<parameter>", Scan("``\n<parameter>"));
        Assert.Equal("<parameter>", Scan("    ```\n<parameter>\n    ````"));
        Assert.Equal("<parameter>", Scan("`open <parameter>"));
        Assert.Equal("<parameter>", Scan("``a`` ` <parameter>"));
        Assert.Equal("<parameter>", Scan("```\nx\n~~~\n```\n<parameter>"));
        Assert.Equal("<parameter>", Scan("```\nx\n```\n<parameter>"));
        Assert.Equal("<parameter>", Scan("```\nx\n````\n<parameter>"));
        Assert.Equal("<parameter>", Scan("`a``b` <parameter>"));
    }

    [Fact(DisplayName = "the quotation mask marks fenced lines and code spans and nothing else")]
    public void QuotationMask_marks_quoted_characters()
    {
        var text = "a `b` c\n```\nd\n```\ne";

        var mask = McpMarkupLeakGate.QuotationMask(text);

        Assert.Equal(text.Length, mask.Length);
        Assert.False(mask[0]);
        Assert.True(mask[2]);
        Assert.True(mask[3]);
        Assert.True(mask[4]);
        Assert.False(mask[5]);
        Assert.True(mask[text.IndexOf('d')]);
        Assert.False(mask[text.IndexOf('e')]);
        Assert.Empty(McpMarkupLeakGate.QuotationMask(""));
    }

    [Fact(DisplayName = "Validate names each prose argument that carries a leak and ignores the rest")]
    public void Validate_names_the_offending_arguments()
    {
        var args = Json(
            "{\"body\":\"x <parameter>\",\"note\":\"y </invoke>\",\"count\":3,\"plain\":\"fine\","
            + "\"code\":\"`<parameter>`\",\"skipped\":\"<parameter>\"}");
        bool Prose(string name) => name != "skipped";

        var refused = McpMarkupLeakGate.Validate("t", Declared, args, Prose)!;
        var one = McpMarkupLeakGate.Validate("t", Declared, Json("{\"body\":\"x <parameter>\"}"), Prose)!;

        Assert.StartsWith(
            "Leaked tool-call markup in the body arguments of tool 't': 'body' carries `<parameter>` outside any code "
            + "span or fence; 'note' carries `</invoke>` outside any code span or fence. ", refused);
        Assert.StartsWith("Leaked tool-call markup in the body argument of tool 't': 'body' carries ", one);
        Assert.Contains("IF YOU MEANT TO QUOTE THIS MARKUP", one);
    }

    [Fact(DisplayName = "Validate answers nothing for a clean call, a call that is no object and no prose argument")]
    public void Validate_passes_clean_calls()
    {
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, Json("{\"a\":\"fine\",\"b\":1}"), _ => true));
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, Json("[\"<parameter>\"]"), _ => true));
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, Json("{\"a\":\"<parameter>\"}"), _ => false));
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, Json("{\"a\":null}"), _ => true));
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, default(JsonElement), _ => true));
    }

    [Fact(DisplayName = "Validate reads the arguments of a call object the same way")]
    public void Validate_reads_McpArguments()
    {
        var args = new McpArguments(Json("{\"body\":\"x <parameter>\"}"));

        Assert.NotNull(McpMarkupLeakGate.Validate("t", Declared, args, _ => true));
        Assert.Null(McpMarkupLeakGate.Validate("t", Declared, args, _ => false));
    }

    [Fact(DisplayName = "the refusal says argument for one offender and arguments for several, and caps its list")]
    public void Refusal_pluralises_and_caps()
    {
        var many = Enumerable.Range(1, 12).Select(i => "'a" + i + "' carries x").ToArray();

        Assert.StartsWith("Leaked tool-call markup in the body argument of tool 't': 'a' carries x. ",
            McpMarkupLeakGate.Refusal("t", ["'a' carries x"]));
        Assert.StartsWith("Leaked tool-call markup in the body arguments of tool 't': ",
            McpMarkupLeakGate.Refusal("t", ["a", "b"]));
        Assert.Contains("and 2 more not named here — 12 in all.", McpMarkupLeakGate.Refusal("t", many));
        Assert.Equal("antml:", McpMarkupLeakGate.HarnessNamespace);
        Assert.Equal(new[] { "parameter", "invoke", "function_calls" }, McpMarkupLeakGate.WrapperElements);
    }
}
