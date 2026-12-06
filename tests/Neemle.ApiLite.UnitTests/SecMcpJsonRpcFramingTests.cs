using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse on the JSON-RPC framing of POST /mcp: oversized, nested, malformed and non-UTF-8 bodies
// are answered as JSON-RPC errors by the library itself and never reach the router (so never a tool).
[Trait("Layer", "Unit")]
public sealed class SecMcpJsonRpcFramingTests
{
    private static readonly string Deep = new string('[', 100) + new string(']', 100);

    public static TheoryData<string, int> Unframed => new()
    {
        { "not json", -32700 },
        { "", -32700 },
        { "{\"jsonrpc\":\"2.0\",\"id\":1,", -32700 },
        { "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":" + Deep + "}", -32700 },
        { Deep, -32700 },
        { "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",}", -32700 },
        { "[1]", -32600 },
        { "42", -32600 },
        { "\"ping\"", -32600 },
        { "null", -32600 },
    };

    [Theory(DisplayName = "[SEC][UC-008] a body that is not JSON, is nested past the reader's depth limit or is not an "
                          + "object is answered -32700 or -32600 by the framing and never reaches the router")]
    [MemberData(nameof(Unframed))]
    public async Task An_unframed_body_never_reaches_the_router(string body, int code)
    {
        var routed = 0;

        var captured = await ServeAsync(Encoding.UTF8.GetBytes(body), (_, _, _) =>
        {
            routed++;
            return Task.FromResult("x");
        });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(code, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[SEC][UC-008] a body that is not valid UTF-8 is answered -32700 and never reaches the router")]
    public async Task A_body_that_is_not_utf8_never_reaches_the_router()
    {
        var routed = 0;
        byte[] head = Encoding.ASCII.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"p");
        byte[] body = [.. head, 0xC3, 0x28, 0xFF, (byte)'"', (byte)'}'];

        var captured = await ServeAsync(body, (_, _, _) => { routed++; return Task.FromResult("x"); });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[SEC][UC-008] a notification whose handler throws is answered 202 with an empty body: the "
                        + "failure is neither reported to the caller nor turned into a result")]
    public async Task A_failing_notification_leaks_nothing()
    {
        var body = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");

        var captured = await ServeAsync(body, (_, _, _) => throw new InvalidOperationException("secret detail"));

        Assert.Equal(202, captured.StatusCode);
        Assert.Empty(captured.Body);
    }

    [Fact(DisplayName = "[SEC][UC-008] the server's body-size refusal propagates out of the framing: it is not "
                        + "swallowed as a parse error, so the host still answers 413 and no handler runs")]
    public async Task The_servers_body_limit_exception_is_not_swallowed()
    {
        var routed = 0;
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Request.Body = new SecLimitedStream();

        await Assert.ThrowsAsync<BadHttpRequestException>(() => McpJsonRpc.ServeAsync(
            ctx, (_, _, _) => { routed++; return Task.FromResult("x"); }));

        Assert.Equal(0, routed);
    }

    public static TheoryData<string> NonStringMethods => new()
    {
        "5", "true", "null", "{\"a\":1}", "[\"ping\"]",
    };

    [Theory(DisplayName = "[SEC][UC-008] a method that is not a string is an unknown method answered -32601: it does "
                          + "not throw out of the framing (an unhandled 500 on an unauthenticated-shaped request)")]
    [MemberData(nameof(NonStringMethods))]
    public async Task A_method_that_is_not_a_string_is_an_unknown_method(string method)
    {
        var body = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":" + method + "}");

        var captured = await ServeAsync(body, (name, _, id) => McpJsonRpc.Route(
            name, id, () => "{}", () => "{}", () => Task.FromResult("{}")));

        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32601, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[SEC][UC-008] a UTF-8 byte order mark is still skipped, so the UTF-8 check refuses bad bytes "
                        + "and not a well-formed request")]
    public async Task A_byte_order_mark_is_skipped()
    {
        var ping = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}");
        byte[] body = [0xEF, 0xBB, 0xBF, .. ping];

        var captured = await ServeAsync(body, (name, _, id) => McpJsonRpc.Route(
            name, id, () => "{}", () => "{}", () => Task.FromResult("{}")));

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", captured.Text);
    }

    private static async Task<Captured> ServeAsync(byte[] body, Func<string?, JsonElement, string, Task<string>> answer)
    {
        var sp = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Body = new MemoryStream(body);
        var result = await McpJsonRpc.ServeAsync(ctx, answer);
        return await CaptureAsync(result, sp);
    }
}
