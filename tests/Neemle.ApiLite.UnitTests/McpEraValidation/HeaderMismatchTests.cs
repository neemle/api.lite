using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class HeaderMismatchTests
{
    private static (string, string[])[] Headers(string method, string? name) =>
        name is null
            ? [ModernHeader, Header(MethodHeader, method)]
            : [ModernHeader, Header(MethodHeader, method), Header(NameHeader, name)];

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a header that disagrees with the body is refused 400 -32020 naming the "
                          + "header, with the id of the request; a case-only difference is a mismatch")]
    [InlineData("tools/list", "echo", ToolsCall, MethodHeader)]
    [InlineData("tools/call", "a", ToolsCall, NameHeader)]
    [InlineData("Tools/Call", "echo", ToolsCall, MethodHeader)]
    [InlineData("tools/call", "Echo", ToolsCall, NameHeader)]
    [InlineData("tools/call", "ECHO", ToolsCall, NameHeader)]
    [InlineData("tools/call ", "echo", ToolsCall, MethodHeader)]
    [InlineData("tools/call", " echo", ToolsCall, NameHeader)]
    [InlineData("tools/call", "echo ", ToolsCall, NameHeader)]
    public async Task A_header_that_disagrees_with_the_body_is_refused(string method, string name, string body, string refused)
    {
        foreach (var eras in new[] { McpEras.Both, McpEras.Modern })
        {
            var answer = await new EraRig { OmitMcpHeaders = true }.RunAsync(eras, body, Headers(method, name));

            Assert.Equal(Mismatch(refused), Describe(answer));
            Assert.Empty(answer.Served);
        }
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] MCP-Protocol-Version 2026-07-28 with a body _meta version that is not it "
                          + "is refused 400 -32020 naming the header, and an equal one is served")]
    [InlineData("2025-06-18", false)]
    [InlineData("2025-11-25", false)]
    [InlineData("garbage", false)]
    [InlineData("2026-07-28", true)]
    public async Task The_header_version_is_compared_with_the_meta_version(string meta, bool served)
    {
        var answer = await new EraRig().RunAsync(McpEras.Both, MetaBody("tools/list", meta), [ModernHeader]);

        if (served) Assert.Equal([ServedList], answer.Served);
        else Assert.Equal(Mismatch(VersionHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a meta version that is no string is no mismatch: it is refused -32602 "
                        + "as a missing field")]
    public async Task A_meta_version_that_is_no_string_is_refused_as_missing()
    {
        const string body = """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":20260728}}}""";

        var answer = await new EraRig().RunAsync(McpEras.Both, body, [ModernHeader]);

        Assert.Equal(
            "400 {\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32602,"
            + "\"message\":\"Invalid params: io.modelcontextprotocol/protocolVersion\"}}",
            Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a notification that disagrees with its headers is refused 400 with id "
                        + "null and no handler runs; one that agrees is accepted 202")]
    public async Task A_notification_is_judged_like_a_request()
    {
        const string body = """{"jsonrpc":"2.0","method":"tools/call","params":{"name":"echo"}}""";
        var rig = new EraRig { OmitMcpHeaders = true };

        var refused = await rig.RunAsync(McpEras.Both, body, Headers("tools/list", null));
        var accepted = await rig.RunAsync(McpEras.Both, body, Headers("tools/call", "echo"));

        Assert.Equal(Mismatch(MethodHeader, "null"), Describe(refused));
        Assert.Empty(refused.Served);
        Assert.Equal(202, accepted.Status);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a body the headers cannot be judged against is answered by its own "
                          + "code (-32700, -32600, -32601, -32602) and a name that is no string is left alone")]
    [InlineData("{", 400, "\"code\":-32700")]
    [InlineData("[]", 400, "\"code\":-32600")]
    [InlineData("\"text\"", 400, "\"code\":-32600")]
    [InlineData("""{"jsonrpc":"2.0","id":7}""", 404, "\"code\":-32601")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":null}""", 404, "\"code\":-32601")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":5}""", 400, "\"code\":-32600")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call"}""", 200, "{\"spy\":\"tools/call\"}")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":"echo"}""", 400, "Invalid params: _meta")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":5}}""", 200, "{\"spy\":\"tools/call\"}")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"arguments":{}}}""", 200, "{\"spy\":\"tools/call\"}")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"echo","x":"\ud800"}}""", 400, "\"code\":-32700")]
    public async Task A_body_that_cannot_be_judged_is_left_to_the_framing(string body, int status, string contains)
    {
        var answer = await new EraRig { OmitMcpHeaders = true }.RunAsync(McpEras.Both, body, Headers("tools/call", "echo"));

        Assert.Equal(status, answer.Status);
        Assert.Contains(contains, answer.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] text that is not valid UTF-16 in the body method or name is a mismatch, "
                          + "never an unhandled exception")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"\ud800"}""", MethodHeader)]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"\udc00"}}""", NameHeader)]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","m\ud800zzzzzzzzzz":1}""", MethodHeader)]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","p\ud800zzzzzzzzzz":1}""", NameHeader, "null")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"n\ud800zzzzzzzzzz":1}}""", NameHeader)]
    public async Task A_lone_surrogate_is_a_mismatch(string body, string refused, string id = "7")
    {
        var answer = await new EraRig { OmitMcpHeaders = true }.RunAsync(
            McpEras.Both, body, Headers(refused == MethodHeader ? "tools/list" : "tools/call", "echo"));

        Assert.Equal(Mismatch(refused, id), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a mismatch is answered 400 -32020 even where the method is not found: the "
                        + "headers are judged before the routing")]
    public async Task A_mismatch_precedes_the_routing()
    {
        var answer = await new EraRig { OmitMcpHeaders = true }.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":7,"method":"unknown/method"}""", Headers("tools/list", null));

        Assert.Equal(Mismatch(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] with every header right an unknown method still answers 404 -32601")]
    public async Task A_right_header_of_an_unknown_method_is_not_found()
    {
        var answer = await new EraRig { OmitMcpHeaders = true }.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":7,"method":"unknown/method"}""", Headers("unknown/method", null));

        Assert.Equal(404, answer.Status);
        Assert.Contains("\"code\":-32601", answer.Body, StringComparison.Ordinal);
    }
}
