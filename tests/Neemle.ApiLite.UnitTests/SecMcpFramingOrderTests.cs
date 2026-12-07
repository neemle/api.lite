using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse on the JSON-RPC framing of POST /mcp. The framing answers in one order: text that is not
// valid (-32700), a document that is not an object (-32600), a method that is neither a string nor null (-32600, id
// null), and only then the id and the router. A request that is wrong in two of these ways gets the earlier answer,
// for a notification and for a request with an id alike, and never reaches the router. The last two rows are the
// single-fault controls of the second answer. The second theory pins the first two answers against each other: a root
// that is not an object and holds text that is not valid is -32700.
[Trait("Layer", "Unit")]
public sealed class SecMcpFramingOrderTests
{
    private static readonly string U = "\\" + "u";

    public static TheoryData<string, int> Doubly => new()
    {
        { "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":5,\"params\":{\"x\":\"" + U + "d800\"}}", -32700 },
        { "{\"jsonrpc\":\"2.0\",\"method\":{},\"params\":{\"x\":\"" + U + "d800\"}}", -32700 },
        { "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":[true],\"" + U + "d800\":1}", -32700 },
        { "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":5}", -32600 },
        { "{\"jsonrpc\":\"2.0\",\"method\":5}", -32600 },
    };

    [Theory(DisplayName = "[SEC][UC-008] text that is not valid is answered -32700 before a method that is not a "
                          + "string is -32600 (id null, never 202 for a notification), and neither is routed")]
    [MemberData(nameof(Doubly))]
    public async Task The_earlier_refusal_wins_and_nothing_is_routed(string body, int code)
    {
        var routed = 0;

        var captured = await Serve(Encoding.UTF8.GetBytes(body), () => routed++);

        Assert.Equal(0, routed);
        Assert.Equal(200, captured.StatusCode);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(code, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("id").ValueKind);
    }

    public static TheoryData<string> MalformedNonObjectRoots => new()
    {
        { "\"" + U + "d800\"" },
        { "[\"" + U + "d800\"]" },
        { "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":{\"x\":\"" + U + "d800\"}}]" },
    };

    [Theory(DisplayName = "[SEC][UC-008] text that is not valid in a root that is not an object (a scalar, an array, a "
                          + "batch-shaped array) is answered -32700, not -32600, with id null, and nothing is routed")]
    [MemberData(nameof(MalformedNonObjectRoots))]
    public async Task A_malformed_root_that_is_not_an_object_is_a_parse_error(string body)
    {
        var routed = 0;

        var captured = await Serve(Encoding.UTF8.GetBytes(body), () => routed++);

        Assert.Equal(0, routed);
        Assert.Equal(200, captured.StatusCode);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("id").ValueKind);
    }

    private static async Task<Captured> Serve(byte[] body, Action routed)
    {
        var sp = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Body = new MemoryStream(body);
        var result = await McpJsonRpc.ServeAsync(ctx, (_, _, _) =>
        {
            routed();
            return Task.FromResult("x");
        });
        return await CaptureAsync(result, sp);
    }
}
