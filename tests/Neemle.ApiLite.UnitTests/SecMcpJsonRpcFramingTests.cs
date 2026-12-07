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

    // A method of a kind that is neither a string nor null is the invalid request (-32600, id null, APIL-27), where a
    // null method is no method and is the unknown method (-32601); neither throws out of the framing.
    public static TheoryData<string, int> NonStringMethods => new()
    {
        { "5", -32600 }, { "true", -32600 }, { "{\"a\":1}", -32600 }, { "[\"ping\"]", -32600 }, { "null", -32601 },
    };

    [Theory(DisplayName = "[SEC][UC-008] a method that is not a string is the invalid request (-32600, id null) and a "
                          + "null method an unknown method (-32601): none throws out of the framing (an unhandled "
                          + "500 on an unauthenticated-shaped request)")]
    [MemberData(nameof(NonStringMethods))]
    public async Task A_method_that_is_not_a_string_is_answered_by_the_framing(string method, int code)
    {
        var body = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":" + method + "}");

        var captured = await ServeAsync(body, (name, _, id) => McpJsonRpc.Route(
            name, id, () => "{}", () => "{}", () => Task.FromResult("{}")));

        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(code, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        if (code == -32600) Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("id").ValueKind);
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

    private static readonly string U = "\\" + "u";

    private static string Rpc(string method) => "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"}";

    public static TheoryData<string> BadEscapes => new()
    {
        Rpc("p" + U + "00zz"),
        Rpc("p" + U + "12"),
        Rpc("p\\q"),
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"p\\",
    };

    [Theory(DisplayName = "[SEC][UC-008] a string with a malformed escape (bad hex, a short unicode escape, an unknown "
                          + "escape, a dangling backslash) is answered -32700 and never reaches the router")]
    [MemberData(nameof(BadEscapes))]
    public async Task A_malformed_escape_never_reaches_the_router(string body)
    {
        var routed = 0;

        var captured = await ServeAsync(
            Encoding.UTF8.GetBytes(body), (_, _, _) => { routed++; return Task.FromResult("x"); });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    public static TheoryData<string> LoneSurrogates => new()
    {
        Rpc("p" + U + "d800"),
        Rpc("p" + U + "dc00"),
        Rpc(U + "d800" + U + "d800"),
    };

    [Theory(DisplayName = "[SEC][UC-008] a lone surrogate escape in the method is answered -32700 and never reaches "
                          + "the router")]
    [MemberData(nameof(LoneSurrogates))]
    public async Task A_lone_surrogate_escape_is_refused(string body)
    {
        var routed = 0;

        var captured = await ServeAsync(
            Encoding.UTF8.GetBytes(body), (_, _, _) => { routed++; return Task.FromResult("x"); });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    public static TheoryData<string> BadTextAnywhere => new()
    {
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"t\",\"arguments\":"
            + "{\"a\":\"x" + U + "d800\"}}}",
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"t\",\"arguments\":"
            + "{\"k" + U + "dc00\":1}}}",
        "{\"jsonrpc\":\"2.0\",\"id\":\"a" + U + "d800\",\"method\":\"ping\"}",
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":{\"list\":[1,\"" + U + "d800\"]}}",
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\",\"params\":{\"x\":\"" + U + "dc00\"}}",
    };

    [Theory(DisplayName = "[SEC][UC-008] a lone surrogate escape ANYWHERE in the document (an argument value, a "
                          + "nested key, the id, an array element, a notification) is answered -32700 before the "
                          + "router, not only in the method")]
    [MemberData(nameof(BadTextAnywhere))]
    public async Task Bad_text_anywhere_is_refused_before_the_router(string body)
    {
        var routed = 0;

        var captured = await ServeAsync(
            Encoding.UTF8.GetBytes(body), (_, _, _) => { routed++; return Task.FromResult("x"); });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory(DisplayName = "[SEC][UC-008] a second byte order mark, or invalid UTF-8 after the first one, is answered "
                          + "-32700 and never reaches the router")]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_repeated_byte_order_mark_or_bad_bytes_after_one_is_refused(int variant)
    {
        var routed = 0;
        byte[] bom = [0xEF, 0xBB, 0xBF];
        byte[] ping = Encoding.UTF8.GetBytes(Rpc("ping"));
        byte[] head = Encoding.ASCII.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"p");
        byte[] body = variant == 1 ? [.. bom, .. bom, .. ping] : [.. bom, .. head, 0xC3, 0x28, (byte)'"', (byte)'}'];

        var captured = await ServeAsync(body, (_, _, _) => { routed++; return Task.FromResult("x"); });

        Assert.Equal(0, routed);
        using var doc = JsonDocument.Parse(captured.Body);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory(DisplayName = "[SEC][UC-008] a body that arrives in pieces on a stream that cannot seek, a multibyte "
                          + "character split across reads included, reaches the router whole")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_fragmented_body_reaches_the_router_whole(int chunk)
    {
        var method = "é日本" + char.ConvertFromUtf32(0x1F600);
        string? seen = null;
        var body = new SecFragmentedStream(Encoding.UTF8.GetBytes(Rpc(method)), chunk);

        await ServeAsync(body, (name, _, _) => { seen = name; return Task.FromResult("{}"); });

        Assert.Equal(method, seen);
    }

    [Theory(DisplayName = "[SEC][UC-008] the server's body-size refusal propagates early, after part of the body, "
                          + "and after a COMPLETE request, and no handler runs")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task The_servers_body_limit_exception_propagates_early_or_late(int mode)
    {
        var routed = 0;
        byte[]? head = mode switch
        {
            1 => Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\","),
            2 => Encoding.UTF8.GetBytes(Rpc("ping")),
            _ => null,
        };

        await Assert.ThrowsAsync<BadHttpRequestException>(() => ServeAsync(
            new SecLimitedStream(head), (_, _, _) => { routed++; return Task.FromResult("x"); }));

        Assert.Equal(0, routed);
    }

    [Fact(DisplayName = "[SEC][UC-008] a cancelled request is not read and not routed: the token reaches the "
                        + "body read")]
    public async Task A_cancelled_request_is_not_routed()
    {
        var routed = 0;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var sp = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = sp, RequestAborted = cancelled.Token };
        ctx.Request.Body = new SecFragmentedStream(Encoding.UTF8.GetBytes(Rpc("ping")), 4);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => McpJsonRpc.ServeAsync(
            ctx, (_, _, _) => { routed++; return Task.FromResult("x"); }));

        Assert.Equal(0, routed);
    }

    private static Task<Captured> ServeAsync(byte[] body, Func<string?, JsonElement, string, Task<string>> answer) =>
        ServeAsync(new MemoryStream(body), answer);

    private static async Task<Captured> ServeAsync(Stream body, Func<string?, JsonElement, string, Task<string>> answer)
    {
        var sp = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Body = body;
        var result = await McpJsonRpc.ServeAsync(ctx, answer);
        return await CaptureAsync(result, sp);
    }
}
