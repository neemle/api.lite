using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// What the body of a modern request must be (MCP 2026-07-28, per-request protocol fields): params._meta with a string
// protocol version and an object of client capabilities, and bad input answered 400. The rig adds nothing here.
[Trait("Layer", "Unit")]
public sealed class ModernBodyTests
{
    private const string Version = "\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"";
    private const string Capabilities = "\"io.modelcontextprotocol/clientCapabilities\":{}";
    private const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    private const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";

    private static EraRig Rig() => new() { OmitMeta = true };

    private static string Request(string method, string? parameters) =>
        "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"" + method + "\""
        + (parameters is null ? "" : ",\"params\":" + parameters) + "}";

    private static string Refused(string member) =>
        "400 {\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32602,\"message\":\"Invalid params: " + member + "\"}}";

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a modern request without a required _meta field, or with one of the "
                          + "wrong kind, is 400 -32602 naming the member, and no handler runs")]
    [InlineData(null, "_meta")]
    [InlineData("\"x\"", "_meta")]
    [InlineData("{}", "_meta")]
    [InlineData("{\"_meta\":\"x\"}", "_meta")]
    [InlineData("{\"_meta\":{}}", VersionKey)]
    [InlineData("{\"_meta\":{" + Capabilities + "}}", VersionKey)]
    [InlineData("{\"_meta\":{\"" + VersionKey + "\":20260728," + Capabilities + "}}", VersionKey)]
    [InlineData("{\"_meta\":{" + Version + "}}", CapabilitiesKey)]
    [InlineData("{\"_meta\":{" + Version + ",\"" + CapabilitiesKey + "\":null}}", CapabilitiesKey)]
    [InlineData("{\"_meta\":{" + Version + ",\"" + CapabilitiesKey + "\":[]}}", CapabilitiesKey)]
    public async Task A_missing_field_is_refused(string? parameters, string member)
    {
        var answer = await Rig().RunAsync(McpEras.Both, Request("tools/list", parameters), [ModernHeader]);

        Assert.Equal(Refused(member), Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] every modern method asks for the fields, one that is not known "
                          + "included")]
    [InlineData("tools/list")]
    [InlineData("tools/call")]
    [InlineData("server/discover")]
    [InlineData("unknown/method")]
    public async Task Every_method_asks_for_them(string method)
    {
        var answer = await Rig().RunAsync(McpEras.Both, Request(method, "{\"name\":\"echo\"}"), [ModernHeader]);

        Assert.Equal(Refused("_meta"), Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Theory(DisplayName = "[UC-041] [APIL-86] a request with both fields is served, with or without clientInfo")]
    [InlineData("")]
    [InlineData(",\"io.modelcontextprotocol/clientInfo\":{\"name\":\"c\",\"version\":\"1\"}")]
    public async Task A_complete_request_is_served(string clientInfo)
    {
        var parameters = "{\"_meta\":{" + Version + "," + Capabilities + clientInfo + "}}";

        var answer = await Rig().RunAsync(McpEras.Both, Request("tools/list", parameters), [ModernHeader]);

        Assert.Equal([ServedList], answer.Served);
    }

    [Fact(DisplayName = "[UC-041] [APIL-86] a notification is not judged for _meta")]
    public async Task A_notification_needs_none()
    {
        var answer = await Rig().RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","method":"tools/list"}""", [ModernHeader]);

        Assert.Equal(202, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] the version checks still come first: a differing _meta version is "
                        + "-32020 and a newer one -32022, before a missing capability is named")]
    public async Task The_version_checks_come_first()
    {
        var older = await Rig().RunAsync(McpEras.Both, MetaBody("tools/list", "2025-06-18"), [ModernHeader]);
        var newer = await Rig().RunAsync(McpEras.Both, MetaBody("tools/list", "2099-01-01"), [ModernHeader]);

        Assert.Equal(Mismatch(VersionHeader), Describe(older));
        Assert.Equal(Unsupported("2099-01-01", "7"), Describe(newer));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a modern body that does not parse is 400 -32700, and one that is no "
                          + "request object is 400 -32600")]
    [InlineData("{", -32700, "Parse error")]
    [InlineData("", -32700, "Parse error")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":"tools/list","x":"\ud800"}""", -32700, "Parse error")]
    [InlineData("[]", -32600, "Invalid Request")]
    [InlineData("\"text\"", -32600, "Invalid Request")]
    [InlineData("null", -32600, "Invalid Request")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":5}""", -32600, "Invalid Request")]
    [InlineData("""{"jsonrpc":"2.0","method":5}""", -32600, "Invalid Request")]
    public async Task Bad_input_is_a_bad_request(string body, int code, string message)
    {
        var answer = await Rig().RunAsync(McpEras.Both, body, [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Equal(
            "400 {\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\"}}",
            Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[UC-041] [APIL-86] a null method with both fields is still the unknown method")]
    public async Task A_null_method_is_not_found()
    {
        var body = "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":null,\"params\":{\"_meta\":{" + Version + ","
                   + Capabilities + "}}}";

        var answer = await Rig().RunAsync(McpEras.Both, body, [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Equal(404, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP a header-only modern request is 400 -32602")]
    public async Task A_header_only_request_is_refused_over_http()
    {
        var rig = new EraRig();
        await using var host = await StartAsync(McpEras.Both, rig);
        using var client = ClientOf(host);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(ToolsList, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(VersionHeader, Modern);
        request.Headers.Add(MethodHeader, "tools/list");

        using var response = await client.SendAsync(request);

        Assert.Equal(400, (int)response.StatusCode);
        Assert.Contains(
            "\"code\":-32602", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(rig.ServedLog);
    }
}
