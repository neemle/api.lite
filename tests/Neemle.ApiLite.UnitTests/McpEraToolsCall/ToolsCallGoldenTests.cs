using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// UC-041 S2 and S5 over real HTTP on a Both host: the goldens are written from the official 2026-07-28 tools page (resultType
// leads every result, an unknown tool is -32602 Unknown tool: <name>) and from the B0 pins for the legacy bytes.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ToolsCallGoldenTests
{
    private const string MissingText =
        """Missing required argument for tool \u0027pin_zeta\u0027: \u0027text\u0027. tools/list publishes these """ +
        """as required, so an absent one is a contract violation the caller was told about in advance \u2014 the """ +
        """whole call is refused here, before dispatch, and nothing was written. An argument sent as JSON null """ +
        """counts as ABSENT rather than as a value, because null is how this server is told to leave something """ +
        """unset; there is no way to send a required argument that means nothing. This is a verdict on the """ +
        """caller\u0027s own input and touches no row, so it never says whether the row a masked tool would """ +
        """have read exists.""";

    [Fact(DisplayName = "[APIL-163] AC1 a modern tools/call answers the legacy result with resultType complete as its "
                        + "first member; the same call on the legacy path answers the B0 bytes")]
    public async Task A_modern_call_answers_the_legacy_result_led_by_resultType()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);

        var modern = await rig.ModernAsync(6, "pin_mid");
        var echo = await rig.ModernAsync(7, "pin_zeta", """{"text":"hi"}""");
        var legacy = await rig.LegacyAsync(6, "pin_mid");

        Assert.Equal(200, modern.Status);
        Assert.StartsWith("application/json", modern.ContentType, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":6,"result":{"resultType":"complete","content":[{"type":"text","text":"idle"}]}}""",
            modern.Body);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":7,"result":{"resultType":"complete","content":[{"type":"text","text":"echo: hi"}]}}""",
            echo.Body);
        Assert.Equal(200, legacy.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":6,"result":{"content":[{"type":"text","text":"idle"}]}}""", legacy.Body);
    }

    [Fact(DisplayName = "[APIL-163] AC1 a tool error keeps its shape and members in their legacy order, led by "
                        + "resultType; the legacy path answers the B0 bytes")]
    public async Task A_tool_error_result_carries_resultType_and_keeps_its_shape()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);

        var modern = await rig.ModernAsync(8, "pin_zeta");
        var legacy = await rig.LegacyAsync(8, "pin_zeta");

        Assert.Equal(200, modern.Status);
        GoldenJson.AssertByteExact(
            $$$$"""
            {"jsonrpc":"2.0","id":8,"result":{"resultType":"complete","isError":true,
            "content":[{"type":"text","text":"{{{{MissingText}}}}"}],
            "structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"validation",
            "message":"{{{{MissingText}}}}"}}}
            """.ReplaceLineEndings(""),
            modern.Body);
        GoldenJson.AssertByteExact(
            $$$$"""
            {"jsonrpc":"2.0","id":8,"result":{"isError":true,"content":[{"type":"text","text":"{{{{MissingText}}}}"}],
            "structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"validation",
            "message":"{{{{MissingText}}}}"}}}
            """.ReplaceLineEndings(""),
            legacy.Body);
    }

    [Fact(DisplayName = "[APIL-163] AC1 a protocol error (a call that names no tool) carries no resultType on either "
                        + "era and is the same answer")]
    public async Task A_protocol_error_carries_no_resultType()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        const string body = """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{}}""";

        var modern = await rig.SendAsync(ToolsCallRig.ModernRequest(body, "pin_mid"));
        var legacy = await rig.SendAsync(ToolsCallRig.Legacy(body));

        const string golden =
            """{"jsonrpc":"2.0","id":4,"error":{"code":-32602,"message":"Invalid params: \u0027name\u0027 is required"}}""";
        Assert.Equal(200, modern.Status);
        GoldenJson.AssertByteExact(golden, modern.Body);
        GoldenJson.AssertByteExact(golden, legacy.Body);
    }

    [Fact(DisplayName = "[APIL-163] AC4 OQ-019.13 an unknown tool is -32602 'Unknown tool: <name>' with HTTP 200 on the "
                        + "modern path and -32601 'Unknown MCP tool: <name>' on the legacy path, whatever the spelling")]
    public async Task An_unknown_tool_is_32602_on_the_modern_path_and_32601_on_the_legacy_path()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);

        foreach (var (id, name) in new[] { (21, "pin_missing"), (22, "PIN_ZETA"), (23, "pin") })
        {
            var modern = await rig.ModernAsync(id, name);
            var legacy = await rig.LegacyAsync(id, name);

            Assert.Equal(200, modern.Status);
            GoldenJson.AssertByteExact(
                $$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32602,"message":"Unknown tool: {{{name}}}"}}""",
                modern.Body);
            Assert.Equal(200, legacy.Status);
            GoldenJson.AssertByteExact(
                $$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32601,"message":"Unknown MCP tool: {{{name}}}"}}""",
                legacy.Body);
        }
    }

    [Fact(DisplayName = "[APIL-163] AC4 a tool the catalogue declares but no dispatcher serves is unknown too: -32602 on "
                        + "the modern path, -32601 on the legacy path")]
    public async Task A_declared_tool_nothing_dispatches_is_unknown_on_both_eras()
    {
        await using var rig = await ToolsCallRig.StartAsync(ToolsCallHosts.Undispatched);

        var modern = await rig.ModernAsync(31, "ghost");
        var legacy = await rig.LegacyAsync(31, "ghost");

        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":31,"error":{"code":-32602,"message":"Unknown tool: ghost"}}""", modern.Body);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":31,"error":{"code":-32601,"message":"Unknown MCP tool: ghost"}}""", legacy.Body);
    }

    [Fact(DisplayName = "[APIL-163] an answer an admission stage already wrote to the response is not written again: "
                        + "the modern path writes nothing for an empty answer")]
    public async Task An_empty_answer_writes_nothing()
    {
        await using var rig = await ToolsCallRig.StartAsync(ToolsCallHosts.Answered);

        var modern = await rig.ModernAsync(41, "answered");
        var legacy = await rig.LegacyAsync(41, "answered");

        Assert.Equal("", modern.Body);
        Assert.Equal(legacy.Status, modern.Status);
        Assert.Equal(legacy.Body, modern.Body);
    }

    [Fact(DisplayName = "[APIL-163] a modern tools/call without an id is a notification: 202 and no body")]
    public async Task A_modern_notification_is_accepted()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        const string body = """{"jsonrpc":"2.0","method":"tools/call","params":{"name":"pin_mid"}}""";

        var reply = await rig.SendAsync(ToolsCallRig.ModernRequest(body, "pin_mid"));

        Assert.Equal(202, reply.Status);
        Assert.Equal("", reply.Body);
    }

    [Fact(DisplayName = "[APIL-163] an unregistered modern method, resources/list, is still the era router's "
                        + "404 -32601")]
    public async Task Other_methods_stay_unregistered()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);
        using var request = ToolsCallRig.Legacy(
            ModernMeta.Complete("""{"jsonrpc":"2.0","id":9,"method":"resources/list"}"""));
        request.Headers.Add("MCP-Protocol-Version", ToolsCallRig.ModernVersion);
        request.Headers.Add("Mcp-Method", "resources/list");

        var reply = await rig.SendAsync(request);

        Assert.Equal(404, reply.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":9,"error":{"code":-32601,"message":"Method not found: resources/list"}}""",
            reply.Body);
    }

    [Fact(DisplayName = "[APIL-163] a modern tools/call parses the request body once")]
    public async Task A_modern_call_parses_the_body_once()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);

        await rig.ModernAsync(51, "pin_mid");

        Assert.Equal(1, rig.Parses.Value);
    }

    [Fact(DisplayName = "[APIL-163] AC4 a handler that runs with no host registered or bound answers every tool unknown: "
                        + "-32602 on the modern path")]
    public async Task With_no_host_every_tool_is_unknown()
    {
        await using var provider = new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();
        using var request = JsonDocument.Parse(ToolsCallRig.Call(61, "anything"));
        var context = new DefaultHttpContext { RequestServices = provider };
        using var response = new MemoryStream();
        context.Response.Body = response;
        var call = new McpModernCall(context, "tools/call", "61", request.RootElement, new McpCaller(null));
        Task<IResult>? answering = null;

        McpWiringProbe.Isolated(() => answering = McpModernToolsCall.HandleAsync(call));
        var result = await answering!;
        await result.ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":61,"error":{"code":-32602,"message":"Unknown tool: anything"}}""",
            Encoding.UTF8.GetString(response.ToArray()));
    }
}
