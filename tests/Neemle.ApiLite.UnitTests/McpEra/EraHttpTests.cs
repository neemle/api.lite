using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EraHttpTests
{
    private const string Version = "MCP-Protocol-Version";
    private const string ToolsList = """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""";
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize"}""";
    private const string Unsupported = "\"error\":{\"code\":-32022,\"message\":\"Unsupported protocol version\",";

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] over HTTP on a Both host: a modern header reaches the modern router, no "
                        + "marker the legacy path, a newer marker is refused")]
    public async Task A_both_host_serves_both_eras_and_refuses_a_newer_marker()
    {
        var rig = new EraRig();
        await using var host = await EraPinHosts.SeamAsync(McpEras.Both, rig);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var modern = await Post(client, ToolsList, (Version, "2026-07-28"));
        var meta = await Post(
            client, """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""");
        var legacy = await Post(client, ToolsList);
        var older = await Post(client, ToolsList, (Version, "2025-11-25"));
        var newer = await Post(client, ToolsList, (Version, "2099-01-01"));

        Assert.Equal(200, modern.Status);
        Assert.Equal("application/json", modern.ContentType);
        GoldenJson.AssertByteExact("""{"spy":"tools/list"}""", modern.Body);
        // APIL-86: a request that only its _meta marks modern carries no MCP-Protocol-Version header and is refused for it.
        Assert.Equal(400, meta.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":7,"error":{"code":-32020,"message":"Missing or invalid header: MCP-Protocol-Version"}}""",
            meta.Body);
        Assert.Contains("\"name\":\"pin_zeta\"", legacy.Body, StringComparison.Ordinal);
        Assert.Equal(legacy.Body, older.Body);
        Assert.Equal(400, newer.Status);
        GoldenJson.AssertByteExact(
            """
            {"jsonrpc":"2.0","id":null,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2026-07-28","2025-06-18"],"requested":"2099-01-01"}}}
            """.ReplaceLineEndings(""),
            newer.Body);
        Assert.Equal(["modern:tools/list:7:"], rig.ServedLog);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] over HTTP on a Legacy-only host: a modern marker is refused naming "
                        + "the legacy version, a legacy request is served")]
    public async Task A_legacy_only_host_refuses_a_modern_marker()
    {
        await using var host = await EraPinHosts.SeamAsync(McpEras.Legacy);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var refused = await Post(client, ToolsList, (Version, "2026-07-28"));
        var served = await Post(client, ToolsList, (Version, "2025-06-18"));

        Assert.Equal(400, refused.Status);
        GoldenJson.AssertByteExact(
            """
            {"jsonrpc":"2.0","id":null,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2025-06-18"],"requested":"2026-07-28"}}}
            """.ReplaceLineEndings(""),
            refused.Body);
        Assert.Equal(200, served.Status);
        Assert.DoesNotContain(Unsupported, served.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] over HTTP on a modern-only host: initialize with no marker and with "
                        + "2025-03-26 is refused, an 8 KB header echoes 64 characters, the modern era is served")]
    public async Task A_modern_only_host_refuses_the_legacy_era()
    {
        var rig = new EraRig();
        await using var host = await EraPinHosts.SeamAsync(McpEras.Modern, rig);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var none = await Post(client, Initialize);
        var older = await Post(client, Initialize, (Version, "2025-03-26"));
        var large = await Post(client, Initialize, (Version, new string('a', 8192)));
        var modern = await Post(client, ToolsList, (Version, "2026-07-28"));
        var unknown = await Post(client, Initialize, (Version, "2026-07-28"));

        GoldenJson.AssertByteExact(
            """
            {"jsonrpc":"2.0","id":1,"error":{"code":-32022,"message":"Unsupported protocol version",
            "data":{"supported":["2026-07-28"]}}}
            """.ReplaceLineEndings(""),
            none.Body);
        Assert.Equal(400, none.Status);
        Assert.Contains("\"requested\":\"2025-03-26\"", older.Body, StringComparison.Ordinal);
        Assert.Contains($"\"requested\":\"{new string('a', 64)}\"}}", large.Body, StringComparison.Ordinal);
        Assert.Equal(200, modern.Status);
        Assert.Equal(404, unknown.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"message":"Method not found: initialize"}}""", unknown.Body);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] over HTTP the version decision precedes a header and meta mismatch")]
    public async Task The_version_decision_precedes_a_mismatch_over_http()
    {
        await using var host = await EraPinHosts.SeamAsync(McpEras.Both, new EraRig());
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var reply = await Post(
            client, """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2025-06-18"}}}""",
            (Version, "2099-01-01"));

        Assert.Equal(400, reply.Status);
        Assert.Contains("\"requested\":\"2099-01-01\"", reply.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-82] GET and DELETE on the modern-only host answer 405 with the headers of the legacy pin")]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task A_method_other_than_post_is_405_on_a_modern_only_host(string method)
    {
        await using var host = await EraPinHosts.SeamAsync(McpEras.Modern, new EraRig());
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(new HttpMethod(method), "/mcp");
        request.Headers.TryAddWithoutValidation("Mcp-Session-Id", "forged-session");
        request.Headers.TryAddWithoutValidation("Last-Event-ID", "42");

        using var response = await client.SendAsync(request);
        var reply = await WireReply.ReadAsync(response);

        Assert.Equal(405, reply.Status);
        Assert.Equal(["Allow: POST", "Content-Length: 0", "Server: Kestrel"], reply.Headers);
    }

    [Fact(DisplayName = "[APIL-82] Mcp-Session-Id and Last-Event-ID change no byte of a modern answer, and no modern "
                        + "answer carries Mcp-Session-Id")]
    public async Task Session_headers_are_ignored_on_the_modern_path()
    {
        var rig = new EraRig();
        await using var host = await EraPinHosts.SeamAsync(McpEras.Both, rig);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        var plain = await Post(client, ToolsList, (Version, "2026-07-28"));
        var withSession = await Post(
            client, ToolsList, (Version, "2026-07-28"), ("Mcp-Session-Id", "forged-session"), ("Last-Event-ID", "42"));
        var unknown = await Post(client, Initialize, (Version, "2026-07-28"), ("Mcp-Session-Id", "forged-session"));

        Assert.Equal(plain.Body, withSession.Body);
        Assert.Equal(plain.Headers, withSession.Headers);
        Assert.DoesNotContain(
            plain.Headers.Concat(withSession.Headers).Concat(unknown.Headers),
            header => header.StartsWith("Mcp-Session-Id", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<WireReply> Post(HttpClient client, string body, params (string Name, string Value)[] headers)
    {
        if (headers.Contains((Version, "2026-07-28"))) body = ModernMeta.Complete(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        // APIL-86: a modern request carries Mcp-Method; the legacy path ignores it.
        using var document = JsonDocument.Parse(body);
        request.Headers.TryAddWithoutValidation("Mcp-Method", document.RootElement.GetProperty("method").GetString());
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }
}
