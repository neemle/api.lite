using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EraRefusalTests
{
    private const string Version = "MCP-Protocol-Version";
    private const string ToolsList = """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""";
    private const string Initialize = """{"jsonrpc":"2.0","id":7,"method":"initialize"}""";

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] a marker newer than supported answers 400, -32022, the enabled versions "
                        + "and the offending value, byte for byte")]
    public async Task A_newer_marker_answers_the_golden_refusal()
    {
        var answer = await new EraRig().RunAsync(McpEras.Both, ToolsList, [(Version, ["2099-01-01"])]);

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            """
            {"jsonrpc":"2.0","id":null,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2026-07-28","2025-06-18"],"requested":"2099-01-01"}}}
            """.ReplaceLineEndings(""),
            answer.Body);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] an 8 KB version header refused on a modern-only host echoes exactly 64 "
                        + "characters")]
    public async Task An_8_KB_header_is_echoed_as_64_characters()
    {
        var answer = await new EraRig().RunAsync(McpEras.Modern, Initialize, [(Version, [new string('a', 8192)])]);

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            $$$$"""
            {"jsonrpc":"2.0","id":7,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2026-07-28"],"requested":"{{{{new string('a', 64)}}}}"}}}
            """.ReplaceLineEndings(""),
            answer.Body);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] a value of exactly 64 characters is echoed whole and one of 65 is cut "
                        + "to 64")]
    public async Task The_echo_limit_is_64_characters_exactly()
    {
        foreach (var (length, echoed) in new[] { (64, 64), (65, 64), (63, 63) })
        {
            var answer = await new EraRig().RunAsync(McpEras.Modern, Initialize, [(Version, [new string('b', length)])]);

            Assert.Contains($"\"requested\":\"{new string('b', echoed)}\"", answer.Body, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] a non-ASCII version header echoes at most 64 characters and never half "
                        + "of a surrogate pair")]
    public async Task A_non_ASCII_header_is_echoed_as_at_most_64_characters()
    {
        var wide = new string('日', 200);
        var pairs = "a" + string.Concat(Enumerable.Repeat("😀", 100));

        var wideAnswer = await new EraRig().RunAsync(McpEras.Modern, Initialize, [(Version, [wide])]);
        var pairsAnswer = await new EraRig().RunAsync(McpEras.Modern, Initialize, [(Version, [pairs])]);

        Assert.Equal(400, wideAnswer.Status);
        Assert.Contains($"\"requested\":\"{string.Concat(Enumerable.Repeat("\\u65E5", 64))}\"", wideAnswer.Body, StringComparison.Ordinal);
        Assert.Contains($"\"requested\":\"a{string.Concat(Enumerable.Repeat("\\uD83D\\uDE00", 31))}\"", pairsAnswer.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] an 8 KB meta-borne version refused on a modern-only host echoes exactly "
                        + "64 characters")]
    public async Task An_8_KB_meta_value_is_echoed_as_64_characters()
    {
        var body = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"initialize\",\"params\":{\"_meta\":"
            + "{\"io.modelcontextprotocol/protocolVersion\":\"" + new string('c', 8192) + "\"}}}";

        var answer = await new EraRig().RunAsync(McpEras.Modern, body);

        Assert.Equal(400, answer.Status);
        Assert.Contains($"\"requested\":\"{new string('c', 64)}\"", answer.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a modern marker on a host with the modern era disabled answers 400 and "
                          + "-32022 naming the legacy version only")]
    [InlineData("header")]
    [InlineData("meta")]
    public async Task A_modern_marker_on_a_legacy_only_host_is_refused(string carrier)
    {
        var rig = new EraRig();
        var answer = carrier == "header"
            ? await rig.RunAsync(McpEras.Legacy, ToolsList, [(Version, ["2026-07-28"])])
            : await rig.RunAsync(
                McpEras.Legacy,
                """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""");

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            $$$$"""
            {"jsonrpc":"2.0","id":{{{{(carrier == "header" ? "null" : "7")}}}},"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2025-06-18"],"requested":"2026-07-28"}}}
            """.ReplaceLineEndings(""),
            answer.Body);
        Assert.Empty(answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a request of the legacy era on a host with the legacy era disabled is "
                          + "never served by the legacy path and answers 400 and -32022 naming the modern version only")]
    [InlineData(null)]
    [InlineData("2025-03-26")]
    public async Task A_legacy_request_on_a_modern_only_host_is_refused(string? version)
    {
        var rig = new EraRig();
        var answer = await rig.RunAsync(McpEras.Modern, Initialize, version is null ? null : [(Version, [version])]);
        var requested = version is null ? "" : ",\"requested\":\"" + version + "\"";

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            "{\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32022,\"message\":\"Unsupported protocol version\","
            + "\"data\":{\"supported\":[\"2026-07-28\"]" + requested + "}}}",
            answer.Body);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] the version decision is made before the meta is compared with the header: "
                        + "a newer header with a different meta answers -32022")]
    public async Task The_version_decision_precedes_a_header_and_meta_mismatch()
    {
        var body = """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"x","_meta":{"io.modelcontextprotocol/protocolVersion":"2025-06-18"}}}""";

        var answer = await new EraRig().RunAsync(McpEras.Both, body, [(Version, ["2099-01-01"])]);

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            """
            {"jsonrpc":"2.0","id":null,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2026-07-28","2025-06-18"],"requested":"2099-01-01"}}}
            """.ReplaceLineEndings(""),
            answer.Body);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] a refusal made after authentication echoes a string or number id as it "
                        + "was spelled and null for any other id or an unreadable body; one made before it echoes null")]
    public async Task The_refusal_echoes_only_a_scalar_id()
    {
        var rig = new EraRig();

        var number = await rig.RunAsync(McpEras.Modern, """{"id":3.50,"method":"ping"}""");
        var text = await rig.RunAsync(McpEras.Modern, """{"id":"req-a","method":"ping"}""");
        var obj = await rig.RunAsync(McpEras.Modern, """{"id":{"a":1},"method":"ping"}""");
        var absent = await rig.RunAsync(McpEras.Modern, """{"method":"ping"}""");
        var broken = await rig.RunAsync(McpEras.Modern, "{\"id\":");
        var array = await rig.RunAsync(McpEras.Modern, "[]");
        var invalidUtf8 = await rig.RunAsync(McpEras.Modern, null, requestBody: new MemoryStream([0x7B, 0xFF, 0xFE, 0x7D]));
        var beforeAuthentication = await rig.RunAsync(
            McpEras.Both, """{"id":9,"method":"ping"}""", [(Version, ["2099-01-01"])]);

        Assert.Contains("\"id\":3.50,", number.Body, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"req-a\",", text.Body, StringComparison.Ordinal);
        foreach (var reply in new[] { obj, absent, broken, array, invalidUtf8, beforeAuthentication })
            Assert.Contains("\"id\":null,", reply.Body, StringComparison.Ordinal);
        Assert.All(
            new[] { number, text, obj, absent, broken, array, invalidUtf8, beforeAuthentication },
            reply => Assert.Equal(400, reply.Status));
    }
}
