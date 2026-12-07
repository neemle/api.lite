using System.Text;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse at the public entry point a host calls with a document it parsed itself (McpHost.
// AnswerAsync, not the library's POST /mcp framing): text that is not valid (a lone surrogate escape anywhere in the
// request) is answered -32700 before any tool argument is read, so no host reaches a lazy GetString that throws.
[Trait("Layer", "Unit")]
public sealed class SecMcpHostEntryPointTests
{
    private static readonly string U = "\\" + "u";

    private static readonly IReadOnlyList<McpToolSpec> Tools =
        [new("thing.get", "get", [new("id", "string", true, null)])];

    private const string Call = "{\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"";

    public static TheoryData<string> BadRequests => new()
    {
        Call + "thing.get\",\"arguments\":{\"id\":\"a" + U + "d800\"}}}",
        Call + "thing" + U + "dc00\",\"arguments\":{\"id\":\"a\"}}}",
        Call + "thing.get\",\"arguments\":{\"id\":\"a\"},\"x" + U + "d800\":1}}",
    };

    [Theory(DisplayName = "[SEC][UC-008] a request document holding a lone surrogate escape, handed straight to "
                          + "McpHost.AnswerAsync, is answered -32700 and no tool is dispatched")]
    [MemberData(nameof(BadRequests))]
    public async Task A_bad_request_document_is_refused_at_the_host_entry_point(string request)
    {
        var host = new CountingHost();

        var answer = await host.Answer(request);

        Assert.Equal(0, host.Dispatched);
        using var doc = JsonDocument.Parse(answer);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[SEC][UC-008] a well-formed request through the same entry point is dispatched once, so "
                        + "the refusals above are the text check")]
    public async Task A_well_formed_request_is_dispatched()
    {
        var host = new CountingHost();

        var answer = await host.Answer(Call + "thing.get\",\"arguments\":{\"id\":\"a\"}}}");

        Assert.Equal(1, host.Dispatched);
        Assert.Contains("ran", answer, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-008] a request document parsed from bytes that are not valid UTF-8, handed to "
                        + "McpHost.AnswerAsync, is answered -32700 and no tool is dispatched")]
    public async Task A_document_parsed_from_invalid_utf8_is_refused_at_the_host_entry_point()
    {
        byte[] head = Encoding.ASCII.GetBytes(Call + "thing.get\",\"arguments\":{\"id\":\"a");
        byte[] bytes = [.. head, 0xC3, 0x28, .. Encoding.ASCII.GetBytes("\"}}}")];
        using var doc = JsonDocument.Parse(bytes);
        var host = new CountingHost();

        var answer = await host.AnswerAsync(
            "tools/call", doc.RootElement, "1", new McpCaller(null), null!, new ApiLiteOptions());

        Assert.Equal(0, host.Dispatched);
        Assert.Contains("-32700", answer, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-008] a notification (no id) with a bad document through the host entry "
                        + "point is answered -32700 for the framing to drop (it replies 202, no body): no dispatch")]
    public async Task A_bad_notification_dispatches_nothing()
    {
        var host = new CountingHost();

        var answer = await host.Answer(Call + "thing.get\",\"arguments\":{\"id\":\"a" + U + "d800\"}}}", "null");

        Assert.Equal(0, host.Dispatched);
        Assert.Contains("-32700", answer, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-008] the initialized notification through the host entry point is answered with "
                        + "nothing at all, so a notification never carries a reply body")]
    public async Task The_initialized_notification_has_no_reply()
    {
        var host = new CountingHost();

        var request = "{\"method\":\"notifications/initialized\"}";

        var answer = await host.Answer(request, "null", "notifications/initialized");

        Assert.Equal("", answer);
        Assert.Equal(0, host.Dispatched);
    }

    [Fact(DisplayName = "[SEC][UC-008] a document nested twenty thousand levels deep (a raised MaxDepth), answered "
                        + "on a thread with a 512 KB stack, is checked without recursion and the host answers it")]
    public async Task A_very_deeply_nested_document_is_walked_without_recursion()
    {
        const int depth = 20_000;
        var deep = "{\"id\":1,\"deep\":" + new string('[', depth) + new string(']', depth) + "}";
        using var doc = JsonDocument.Parse(deep, new JsonDocumentOptions { MaxDepth = depth + 10 });
        var host = new CountingHost();

        var answer = await OnSmallStack(() => host.AnswerAsync(
            "tools/list", doc.RootElement, "1", new McpCaller(null), null!, new ApiLiteOptions()))
            .WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Contains("thing.get", answer, StringComparison.Ordinal);
    }

    // A recursive walk of that depth needs far more than the stack given here, so it ends the process: the test is red.
    // The thread is a background one and the caller waits a bounded time, so a walk that never ends fails the test
    // (a timeout) and cannot keep the test host alive.
    private static Task<string> OnSmallStack(Func<Task<string>> work)
    {
        var done = new TaskCompletionSource<string>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(work().GetAwaiter().GetResult()); }
            catch (Exception e) { done.SetException(e); }
        }, 512 * 1024) { IsBackground = true };
        thread.Start();
        return done.Task;
    }

    // APIL-19 FULL round 1 (reviewer artifact SEC-02): section 803 provenance, placed unchanged.
    [Theory]
    [InlineData("[]", "tools/call")]
    [InlineData("[1,2,3]", "tools/call")]
    [InlineData("42", "tools/call")]
    [InlineData("true", "tools/call")]
    [InlineData("false", "tools/call")]
    [InlineData("\"hello\"", "tools/call")]
    [InlineData("null", "tools/call")]
    [InlineData("[]", "tools/list")]
    [InlineData("42", "tools/list")]
    [InlineData("null", "tools/list")]
    [InlineData("[]", "initialize")]
    [InlineData("null", "initialize")]
    public async Task Non_object_request_is_an_invalid_request(string json, string method)
    {
        using var doc = JsonDocument.Parse(json);
        var host = new CountingHost();

        var answer = await host.AnswerAsync(
            method, doc.RootElement, "1", new McpCaller(null), null!, new ApiLiteOptions());

        Assert.Equal(0, host.Dispatched);

        using var response = JsonDocument.Parse(answer);

        Assert.Equal(-32600, response.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        Assert.False(response.RootElement.TryGetProperty("result", out _));
    }

    [Theory]
    [InlineData("tools/call")]
    [InlineData("tools/list")]
    [InlineData("initialize")]
    public async Task Undefined_request_is_an_invalid_request(string method)
    {
        var host = new CountingHost();

        var answer = await host.AnswerAsync(
            method, default(JsonElement), "1", new McpCaller(null), null!, new ApiLiteOptions());

        Assert.Equal(0, host.Dispatched);

        using var response = JsonDocument.Parse(answer);

        Assert.Equal(-32600, response.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    public static TheoryData<string> BadNonObjectRoots => new()
    {
        "\"a" + U + "d800\"",
        "[\"a" + U + "d800\"]",
    };

    // QA O1 (mutant Q4: the non-object check before the well-formed check answers -32600 here).
    [Theory(DisplayName = "[SEC][UC-008] a request document that is not an object and also holds a lone surrogate "
                          + "escape (a scalar, an array) is answered -32700, not -32600, and nothing is dispatched")]
    [MemberData(nameof(BadNonObjectRoots))]
    public async Task A_malformed_non_object_root_is_a_parse_error(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var host = new CountingHost();

        var answer = await host.AnswerAsync(
            "tools/call", doc.RootElement, "1", new McpCaller(null), null!, new ApiLiteOptions());

        Assert.Equal(0, host.Dispatched);
        using var response = JsonDocument.Parse(answer);
        Assert.Equal(-32700, response.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    private sealed class CountingHost : McpHost
    {
        public int Dispatched { get; private set; }

        protected override IReadOnlyList<McpToolSpec> Catalogue => Tools;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            Dispatched++;
            return Task.FromResult(McpWire.ToolText(id, "ran"));
        }

        public Task<string> Answer(
            string request, string id = "1", string method = "tools/call", int maxDepth = 64)
        {
            using var doc = JsonDocument.Parse(request, new JsonDocumentOptions { MaxDepth = maxDepth });
            return AnswerAsync(
                method, doc.RootElement.Clone(), id, new McpCaller(null), null!, new ApiLiteOptions());
        }
    }
}
