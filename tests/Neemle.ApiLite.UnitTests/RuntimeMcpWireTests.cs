using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the MCP wire helpers called directly, every branch of every writer.
[Trait("Layer", "Unit")]
public sealed class RuntimeMcpWireTests
{
    [Fact(DisplayName = "an envelope carries the id and the result raw")]
    public void An_envelope_carries_id_and_result()
    {
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":7,\"result\":{\"a\":1}}", McpWire.Envelope("7", "{\"a\":1}"));
        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":\"x\",\"result\":{}}", McpWire.Envelope("\"x\"", "{}"));
    }

    [Fact(DisplayName = "an RPC error carries its code and message, escaped")]
    public void An_rpc_error_carries_code_and_message()
    {
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"a \\u0022b\\u0022\"}}",
            McpWire.RpcError("null", -32700, "a \"b\""));
    }

    [Fact(DisplayName = "tool text carries its text and a structured half only when given one")]
    public void Tool_text_has_an_optional_structured_half()
    {
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"hi\"}]}}",
            McpWire.ToolText("1", "hi"));
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"hi\"}],"
            + "\"structuredContent\":{\"k\":2}}}",
            McpWire.ToolText("1", "hi", "{\"k\":2}"));
    }

    [Fact(DisplayName = "a tool error is flagged and carries a structured half only when given one")]
    public void A_tool_error_has_an_optional_structured_half()
    {
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"isError\":true,"
            + "\"content\":[{\"type\":\"text\",\"text\":\"no\"}]}}",
            McpWire.ToolError("1", "no"));
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"isError\":true,"
            + "\"content\":[{\"type\":\"text\",\"text\":\"no\"}],\"structuredContent\":{\"k\":2}}}",
            McpWire.ToolError("1", "no", "{\"k\":2}"));
    }

    [Theory(DisplayName = "the error envelope names the kind, and an unknown kind reads as validation")]
    [InlineData(OutcomeErrorKind.Validation, "validation")]
    [InlineData(OutcomeErrorKind.Forbidden, "forbidden")]
    [InlineData(OutcomeErrorKind.NotFound, "notFound")]
    [InlineData(OutcomeErrorKind.Conflict, "conflict")]
    [InlineData((OutcomeErrorKind)42, "validation")]
    public void The_error_envelope_names_the_kind(OutcomeErrorKind kind, string name) =>
        Assert.Equal(
            "{\"schemaVersion\":1,\"type\":\"tool_error\",\"kind\":\"" + name + "\",\"message\":\"m\"}",
            McpWire.BuildToolErrorEnvelope(kind, "m"));

    [Fact(DisplayName = "an outcome becomes tool text, tool text with a structured half, or an error envelope")]
    public void An_outcome_becomes_a_tool_result()
    {
        var ok = McpWire.ToToolResult("1", Outcome<int>.Ok(5), v => "v" + v);
        var structured = McpWire.ToToolResult("1", Outcome<int>.Ok(5), v => "v" + v, v => "{\"v\":" + v + "}");
        var failed = McpWire.ToToolResult(
            "1", Outcome<int>.NotFound("gone"), _ => throw new InvalidOperationException());

        Assert.Equal(McpWire.ToolText("1", "v5"), ok);
        Assert.Equal(McpWire.ToolText("1", "v5", "{\"v\":5}"), structured);
        Assert.Equal(
            McpWire.ToolError("1", "gone", McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.NotFound, "gone")), failed);
    }

    [Theory(DisplayName = "JSON string escaping covers quote, backslash, line ends, tab, controls and plain text")]
    [InlineData("plain é", "plain é")]
    [InlineData("a\"b", "a\\\"b")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("a\nb\rc\td", "a\\nb\\rc\\td")]
    [InlineData("a\u0001b\u001f", "a\\u0001b\\u001f")]
    [InlineData("", "")]
    public void J_escapes_what_json_needs(string input, string expected) =>
        Assert.Equal(expected, McpWire.J(input));

    private const string Plain =
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"t\"}],"
        + "\"structuredContent\":{\"keep\":1,\"notice\":\"old\"}}}";

    private static string Notice(string response) =>
        McpWire.WithNotice(response, "notice", "C", "key", "msg", "prose");

    [Fact(DisplayName = "a notice replaces the field in the structured half and appends the prose to the content")]
    public void A_notice_replaces_the_field_and_appends_the_prose()
    {
        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"t\"},"
            + "{\"type\":\"text\",\"text\":\"prose\"}],\"structuredContent\":{\"keep\":1,"
            + "\"notice\":{\"code\":\"C\",\"messageKey\":\"key\",\"message\":\"msg\"}}}}",
            Notice(Plain));
    }

    [Fact(DisplayName = "a notice creates the content and the structured half when the result has neither")]
    public void A_notice_creates_the_missing_halves()
    {
        var result = Notice("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"x\":true}}");

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"x\":true,\"content\":[{\"type\":\"text\",\"text\":\"prose\"}],"
            + "\"structuredContent\":{\"notice\":{\"code\":\"C\",\"messageKey\":\"key\",\"message\":\"msg\"}}}}",
            result);
    }

    [Fact(DisplayName = "a content that is no array and a structured half that is no object are copied as they are")]
    public void A_notice_keeps_halves_of_another_shape()
    {
        var result = Notice("{\"id\":1,\"result\":{\"content\":3,\"structuredContent\":[1]}}");

        Assert.Equal(
            "{\"id\":1,\"result\":{\"content\":3,\"structuredContent\":[1],\"content\":[{\"type\":\"text\","
            + "\"text\":\"prose\"}],\"structuredContent\":{\"notice\":{\"code\":\"C\",\"messageKey\":\"key\","
            + "\"message\":\"msg\"}}}}",
            result);
    }

    [Theory(DisplayName = "a response that is not an object with an object result is returned untouched")]
    [InlineData("[1]")]
    [InlineData("{\"id\":1}")]
    [InlineData("{\"id\":1,\"result\":3}")]
    [InlineData("{\"id\":1,\"error\":{\"code\":1}}")]
    public void A_notice_leaves_other_responses_alone(string response) =>
        Assert.Equal(response, Notice(response));
}
