using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public abstract class LegacyWirePinsBase : IAsyncLifetime
{
    private const string Json = "application/json";
    private const string EventStream = "text/event-stream";
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize"}""";
    private const string ToolsList = """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""";

    private static readonly string ToolsListAnswer = """
        {"jsonrpc":"2.0","id":2,"result":{"tools":[
        {"name":"pin_zeta","description":"Echoes the text.","inputSchema":{"type":"object",
        "properties":{"text":{"type":"string","description":"what to echo"}},"required":["text"]}},
        {"name":"pin_alpha","description":"Counts.","inputSchema":{"type":"object",
        "properties":{"count":{"type":"integer"}}},"outputSchema":{"type":"object"}},
        {"name":"pin_mid","description":"Does nothing.","inputSchema":{"type":"object"}}]}}
        """.ReplaceLineEndings("");

    private const string MissingText =
        """Missing required argument for tool \u0027pin_zeta\u0027: \u0027text\u0027. tools/list publishes these """ +
        """as required, so an absent one is a contract violation the caller was told about in advance \u2014 the """ +
        """whole call is refused here, before dispatch, and nothing was written. An argument sent as JSON null """ +
        """counts as ABSENT rather than as a value, because null is how this server is told to leave something """ +
        """unset; there is no way to send a required argument that means nothing. This is a verdict on the """ +
        """caller\u0027s own input and touches no row, so it never says whether the row a masked tool would """ +
        """have read exists.""";

    private HttpClient client = null!;

    public async Task InitializeAsync() =>
        client = new HttpClient { BaseAddress = await StartHostAsync(), Timeout = TimeSpan.FromSeconds(10) };

    public async Task DisposeAsync()
    {
        client.Dispose();
        await StopHostAsync();
    }

    protected abstract Task<Uri> StartHostAsync();

    protected abstract Task StopHostAsync();

    [Fact(DisplayName = "[APIL-77] initialize answers protocolVersion 2025-06-18 and the capabilities {\"tools\":{}}, "
                        + "byte for byte")]
    public async Task Initialize_answers_the_legacy_bytes()
    {
        var reply = await PostAsync(Initialize);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact("""
            {"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},
            "serverInfo":{"name":"pin-server","version":"1.2.3"}}}
            """.ReplaceLineEndings(""), reply.Body);
    }

    [Fact(DisplayName = "[APIL-77] tools/list answers the catalogue in its declared order, byte for byte")]
    public async Task Tools_list_answers_the_catalogue_bytes()
    {
        var reply = await PostAsync(ToolsList);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(ToolsListAnswer, reply.Body);
    }

    [Theory(DisplayName = "[APIL-77] MCP-Protocol-Version 2025-06-18 and 2025-03-26 on tools/list answer the bytes "
                          + "of no header (the Origin header is not pinned here)")]
    [InlineData(null)]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    public async Task A_protocol_version_header_is_served_as_no_header(string? version)
    {
        var reply = await PostAsync(ToolsList, version: version);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(ToolsListAnswer, reply.Body);
    }

    [Fact(DisplayName = "[APIL-77] tools/call of each fixture tool answers its success bytes")]
    public async Task Tools_call_answers_the_success_bytes()
    {
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"pin_zeta","arguments":{"text":"hi"}}}""",
            """{"jsonrpc":"2.0","id":4,"result":{"content":[{"type":"text","text":"echo: hi"}]}}""");
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"pin_alpha","arguments":{"count":3}}}""",
            """{"jsonrpc":"2.0","id":5,"result":{"content":[{"type":"text","text":"counted"}]}}""");
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"pin_mid"}}""",
            """{"jsonrpc":"2.0","id":6,"result":{"content":[{"type":"text","text":"idle"}]}}""");
    }

    [Fact(DisplayName = "[APIL-77] tools/call without a required argument answers the validation tool error bytes")]
    public async Task Tools_call_answers_the_validation_tool_error_bytes()
    {
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"pin_zeta","arguments":{}}}""",
            $$$$"""
            {"jsonrpc":"2.0","id":8,"result":{"isError":true,"content":[{"type":"text","text":"{{{{MissingText}}}}"}],
            "structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"validation",
            "message":"{{{{MissingText}}}}"}}}
            """.ReplaceLineEndings(""));
    }

    [Fact(DisplayName = "[APIL-77] tools/call of a tool the catalogue does not hold answers the legacy code -32601")]
    public async Task Tools_call_of_an_unknown_tool_answers_the_legacy_code()
    {
        foreach (var (id, name) in new[] { (21, "pin_missing"), (22, "PIN_ZETA"), (23, "pin") })
            await AssertAnswers(
                $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"{{{name}}}"}}""",
                $$$"""
                {"jsonrpc":"2.0","id":{{{id}}},
                "error":{"code":-32601,"message":"Unknown MCP tool: {{{name}}}"}}
                """.ReplaceLineEndings(""));
    }

    [Fact(DisplayName = "[APIL-77] ping answers an empty result and echoes the id as it was spelled")]
    public async Task Ping_answers_an_empty_result()
    {
        await AssertAnswers("""{"jsonrpc":"2.0","id":7,"method":"ping"}""", """{"jsonrpc":"2.0","id":7,"result":{}}""");
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":"req-a","method":"ping"}""", """{"jsonrpc":"2.0","id":"req-a","result":{}}""");
        await AssertAnswers(
            """{"jsonrpc":"2.0","id":3.50,"method":"ping"}""", """{"jsonrpc":"2.0","id":3.50,"result":{}}""");
    }

    [Fact(DisplayName = "[APIL-77] a notification without an id is accepted with 202 and no body")]
    public async Task A_notification_is_accepted_with_202()
    {
        foreach (var method in new[] { "notifications/initialized", "notifications/cancelled", "notifications/other" })
        {
            var reply = await PostAsync($$$"""{"jsonrpc":"2.0","method":"{{{method}}}"}""");

            Assert.Equal(202, reply.Status);
            Assert.Equal("", reply.Body);
        }
    }

    [Fact(DisplayName = "[APIL-77] an unknown method answers the legacy code -32601 with the method named")]
    public async Task An_unknown_method_answers_the_legacy_code()
    {
        foreach (var (id, method) in new[] { (31, "resources/list"), (32, "prompts/list"), (33, "tools/other") })
            await AssertAnswers(
                $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"{{{method}}}"}""",
                $$$"""
                {"jsonrpc":"2.0","id":{{{id}}},
                "error":{"code":-32601,"message":"Method not found: {{{method}}}"}}
                """.ReplaceLineEndings(""));
    }

    [Theory(DisplayName = "[APIL-77] GET and DELETE on the MCP path answer 405 with the complete header set as "
                          + "observed on the base")]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task A_method_other_than_post_is_answered_405_with_the_observed_headers(string method)
    {
        var reply = await SendAsync(new HttpMethod(method));

        Assert.Equal(405, reply.Status);
        Assert.Equal("", reply.Body);
        Assert.Equal(["Allow: POST", "Content-Length: 0", "Server: Kestrel"], reply.Headers);
    }

    [Fact(DisplayName = "[APIL-77] no answer is an event stream, whatever the request accepts")]
    public async Task No_answer_is_an_event_stream()
    {
        var initialized = await PostAsync(Initialize, accept: "application/json, " + EventStream);
        var listed = await PostAsync(ToolsList, accept: EventStream);
        var got = await SendAsync(HttpMethod.Get, EventStream);

        Assert.Equal([Json, Json, ""], new[] { initialized.ContentType, listed.ContentType, got.ContentType });
        Assert.DoesNotContain(EventStream, initialized.Headers.Concat(listed.Headers).Concat(got.Headers));
    }

    private async Task AssertAnswers(string request, string golden)
    {
        var reply = await PostAsync(request);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(golden, reply.Body);
    }

    private async Task<WireReply> PostAsync(string body, string? version = null, string? accept = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (version is not null) request.Headers.Add("MCP-Protocol-Version", version);
        if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        return await Send(request);
    }

    private async Task<WireReply> SendAsync(HttpMethod method, string? accept = null)
    {
        using var request = new HttpRequestMessage(method, "/mcp");
        if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        return await Send(request);
    }

    private async Task<WireReply> Send(HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }
}
