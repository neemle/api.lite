using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class McpWireNoticeTests
{
    private const string ToolResult =
        """{"jsonrpc":"2.0","id":7,"result":{"content":[{"type":"text","text":"hello"}],"structuredContent":{"schemaVersion":1,"type":"thing","n":3}}}""";

    private static JsonElement Result(string response)
    {
        using var doc = JsonDocument.Parse(response);
        return doc.RootElement.GetProperty("result").Clone();
    }

    [Fact(DisplayName = "the notice is carried in structuredContent, read directly, beside every field the tool already returned, and the prose gets one extra line")]
    public void The_notice_is_in_structured_content()
    {
        var carried = McpWire.WithNotice(ToolResult, "notice", "closed", "closed.session_continues", "m", "p");

        var result = Result(carried);
        var structured = result.GetProperty("structuredContent");
        Assert.Equal("closed", structured.GetProperty("notice").GetProperty("code").GetString());
        Assert.Equal("m", structured.GetProperty("notice").GetProperty("message").GetString());
        Assert.Equal("closed.session_continues", structured.GetProperty("notice").GetProperty("messageKey").GetString());
        Assert.Equal(3, structured.GetProperty("n").GetInt32());
        Assert.Equal("thing", structured.GetProperty("type").GetString());
        Assert.Equal(["hello", "p"], result.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("text").GetString()));
        using var doc = JsonDocument.Parse(carried);
        Assert.Equal(7, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
    }


    [Fact(DisplayName = "a result with no structured half gets one carrying the notice, an error result keeps its flag, an existing notice field is replaced not duplicated, and a JSON-RPC error is returned untouched")]
    public void The_notice_wire_covers_the_other_shapes()
    {
        const string prose = """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"only prose"}]}}""";
        const string error = """{"jsonrpc":"2.0","id":2,"result":{"isError":true,"content":[{"type":"text","text":"bad"}]}}""";
        const string rpc = """{"jsonrpc":"2.0","id":3,"error":{"code":-32601,"message":"nope"}}""";
        const string stale = """{"jsonrpc":"2.0","id":4,"result":{"content":[],"structuredContent":{"notice":{"code":"old"},"k":1}}}""";

        var bare = Result(McpWire.WithNotice(prose, "notice", "c", "k", "m", "p"));
        Assert.Equal("c", bare.GetProperty("structuredContent").GetProperty("notice").GetProperty("code").GetString());
        Assert.Equal(2, bare.GetProperty("content").GetArrayLength());

        var failed = Result(McpWire.WithNotice(error, "notice", "c", "k", "m", "p"));
        Assert.True(failed.GetProperty("isError").GetBoolean());
        Assert.Equal("c", failed.GetProperty("structuredContent").GetProperty("notice").GetProperty("code").GetString());

        Assert.Equal(rpc, McpWire.WithNotice(rpc, "notice", "c", "k", "m", "p"));

        var replaced = Result(McpWire.WithNotice(stale, "notice", "c", "k", "m", "p")).GetProperty("structuredContent");
        Assert.Equal("c", replaced.GetProperty("notice").GetProperty("code").GetString());
        Assert.Equal(1, replaced.GetProperty("k").GetInt32());
        Assert.Equal(2, replaced.EnumerateObject().Count());
    }


    [Fact(DisplayName = "the shape is decided ONCE where the checks live: the renderer is ToolError plus the "
                        + "validation envelope, and it is the only thing any of the pre-dispatch call sites can return")]
    public void The_shape_is_decided_where_the_checks_live()
    {
        Assert.Equal(
            McpWire.ToolError("1", "m", McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, "m")),
            McpArgumentValidation.RefusedBeforeDispatch("1", "m"),
            StringComparer.Ordinal);

        Assert.Equal(
            """{"jsonrpc":"2.0","id":1,"result":{"isError":true,"content":[{"type":"text","text":"m"}],"structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"validation","message":"m"}}}""",
            McpArgumentValidation.RefusedBeforeDispatch("1", "m"),
            StringComparer.Ordinal);
    }


}
