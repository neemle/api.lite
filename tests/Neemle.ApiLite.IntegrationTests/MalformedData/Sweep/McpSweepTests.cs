using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class McpSweepTests(SweepHost sweep)
{
    private const string Modern = "2026-07-28";

    private static readonly string[] Junk =
    [
        "\"x\"", "7", "1.5", "1e999", "true", "{}", "[]", "[null]", "[7]", "\"\\ud800\"", "{\"\\ud800\":1}",
    ];

    private static readonly Dictionary<string, string[]> Readable = new()
    {
        ["str"] = ["\"x\""],
        ["maybestr"] = ["\"x\""],
        ["int"] = ["7"],
        ["maybeint"] = ["7"],
        ["double"] = ["7", "1.5"],
        ["maybedouble"] = ["7", "1.5"],
        ["bool"] = ["true"],
        ["maybebool"] = ["true"],
        ["strs"] = ["[]", "\"x\""],
        ["guids"] = ["[]"],
        ["cint"] = ["7"],
        ["sint"] = ["7"],
        ["sdouble"] = ["7", "1.5"],
        ["lines"] = ["[]"],
    };

    public static TheoryData<string, string> Arguments()
    {
        var rows = new TheoryData<string, string>();
        foreach (var (tool, _) in SweepMcp.Tools)
        foreach (var value in Junk.Except(Readable.GetValueOrDefault(tool, []))) rows.Add(tool, value);
        return rows;
    }

    private static HttpRequestMessage Sent(string body, string? method, string? name = null)
    {
        // A modern request carries the two per-request _meta fields, so that it reaches what the row is about.
        var sent = method is null ? body : ModernMeta.Complete(body);
        var request = SweepHost.Request(HttpMethod.Post, "/mcp", SweepHost.Utf8(sent));
        request.Headers.Add(SecHeaderAuthenticator.Header, SweepHost.User);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        if (method is not null)
        {
            request.Headers.Add("MCP-Protocol-Version", Modern);
            request.Headers.Add("Mcp-Method", method);
        }

        if (name is not null) request.Headers.Add("Mcp-Name", name);
        return request;
    }

    private async Task<SweepHost.Answer> Post(string body, string? method = null, string? name = null) =>
        await (await sweep.Mcp()).Send(Sent(body, method, name));

    private static string Rpc(string method, string parameters) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + parameters + "}";

    private static void Refused(SweepHost.Answer answer)
    {
        Assert.False(answer.Status is 401 or >= 500, answer.Status + " " + answer.Text);
        Assert.False(answer.Ran, "the action ran: " + answer.Text);
        Assert.DoesNotContain("Unknown", answer.Text, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(answer.Text);
        var root = document.RootElement;
        if (root.TryGetProperty("error", out var error))
            Assert.NotEqual(-32603, error.GetProperty("code").GetInt32());
        else Assert.True(root.GetProperty("result").GetProperty("isError").GetBoolean(), answer.Text);
    }

    private Task<SweepHost.Answer> Tool(string tool, string arguments) =>
        Post(Rpc("tools/call", $$"""{"name":"sweep.{{tool}}","arguments":{{arguments}}}"""));

    private async Task RefusedCall(string tool, string arguments) => Refused(await Tool(tool, arguments));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a malformed value of every argument binder answers in the MCP error "
                          + "shape and the action does not run")]
    [MemberData(nameof(Arguments))]
    public Task A_malformed_argument_is_refused(string tool, string value) =>
        RefusedCall(tool, "{\"value\":" + value + "}");

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a malformed nested value answers in the MCP error shape")]
    [InlineData("lines", """{"value":[{"count":"x"}]}""")]
    [InlineData("lines", """{"value":[{"count":1,"weight":1e999}]}""")]
    [InlineData("lines", """{"value":[null]}""")]
    [InlineData("doc", "\"owner\":\"x\",\"wide\":1")]
    [InlineData("doc", "\"wide\":1e999")]
    [InlineData("doc", "\"wide\":1,\"parts\":[null]")]
    [InlineData("doc", "\"wide\":1,\"parts\":[{\"label\":\"\\ud800\"}]")]
    [InlineData("doc", "\"wide\":1,\"fields\":{\"a\":{\"b\":{}}}")]
    [InlineData("doc", "\"wide\":1,\"fields\":{\"a\":\"\\ud800\"}")]
    public Task A_malformed_nested_value_is_refused(string tool, string arguments) =>
        RefusedCall(tool, tool == "doc" ? DocArguments(arguments) : arguments);

    private static string DocArguments(string members) =>
        "{" + (members.Contains("owner", StringComparison.Ordinal) ? "" : "\"owner\":\"" + SweepHost.User + "\",")
        + members + "}";

    private const string OtherId = "66666666-6666-6666-6666-666666666666";

    [Theory(DisplayName = "[SEC][APIL-208 AC15] two spellings of one argument with different values, and an unknown "
                          + "member of a list record, are refused by name")]
    [InlineData("alias", $$"""{"id":"zzz","thingId":"{{OtherId}}"}""", "appears more than once")]
    [InlineData("alias", $$"""{"id":"{{SweepHost.User}}","thingId":"{{OtherId}}"}""", "appears more than once")]
    [InlineData("lines", """{"value":[{"count":1,"wieght":5}]}""", "wieght")]
    public async Task A_dropped_value_is_refused(string tool, string arguments, string named)
    {
        var answer = await Tool(tool, arguments);

        Assert.False(answer.Ran, "the action ran: " + answer.Text);
        Assert.Contains(named, answer.Text, StringComparison.Ordinal);
        Assert.Contains("\"isError\":true", answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-208 AC15] one spelling, or two with the same value, reaches the action")]
    [InlineData($$"""{"thingId":"{{OtherId}}"}""")]
    [InlineData($$"""{"id":"{{OtherId}}","thingId":"{{OtherId}}"}""")]
    public async Task One_value_runs(string arguments)
    {
        var answer = await Tool("alias", arguments);

        Assert.True(answer.Ran, answer.Text);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a null element in a list or a [Valid] collection is refused naming "
                          + "its path")]
    [InlineData("lines", """{"value":[{"count":1},null]}""", "value[1]")]
    [InlineData("doc", "\"wide\":1,\"parts\":[{\"label\":\"a\"},null]", "parts[1]")]
    public async Task A_null_element_names_its_path(string tool, string arguments, string path)
    {
        var answer = await Tool(tool, tool == "doc" ? DocArguments(arguments) : arguments);

        Assert.False(answer.Ran, "the action ran: " + answer.Text);
        Assert.Contains("\"isError\":true", answer.Text, StringComparison.Ordinal);
        Assert.Contains(path, answer.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "[APIL-208 AC15] a readable call reaches the action")]
    public async Task A_readable_call_runs()
    {
        var answer = await Tool("doc", DocArguments("\"wide\":1,\"parts\":[{\"label\":\"a\"}]"));

        Assert.True(answer.Ran, answer.Text);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a modern request whose header lookup meets a member name with a "
                          + "lone surrogate answers 400, never 500")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{},"p\ud800zzzzzzzzzz":1}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","m\ud800zzzzzzzzzz":1}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"n\ud800zzzzzzzzzz":1}}""")]
    public async Task A_lone_surrogate_name_answers_400(string body)
    {
        var answer = await Post(body, "tools/call", "sweep.str");

        Assert.Equal((400, false), (answer.Status, answer.Ran));
    }

    [Fact(DisplayName = "[SEC][APIL-208 AC15] a lone surrogate name the header lookup does not meet is left to the "
                        + "framing: a parse error, not a server error")]
    public async Task A_name_the_lookup_does_not_meet_is_a_parse_error()
    {
        var answer = await Post(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","p\ud800zzzzzzzzzz":1,"params":{}}""", "tools/call",
            "sweep.str");

        Refused(answer);
        Assert.Contains("-32700", answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] malformed events/list and subscriptions/listen parameters are "
                          + "refused as invalid parameters or a parse error, never 401 or 500, and nothing runs")]
    [InlineData("events/list", "7")]
    [InlineData("events/list", """{"cursor":{}}""")]
    [InlineData("events/list", """{"cursor":"\ud800"}""")]
    [InlineData("events/list", """{"a\ud800zzzzzzzzzz":1}""")]
    [InlineData("subscriptions/listen", "7")]
    [InlineData("subscriptions/listen", """{"notifications":7}""")]
    [InlineData("subscriptions/listen", """{"notifications":"\ud800"}""")]
    [InlineData("subscriptions/listen", """{"notifications":{"a\ud800zzzzzzzzzzzzzzzzzzzz":1}}""")]
    public async Task Malformed_event_parameters_are_not_server_errors(string method, string parameters)
    {
        var answer = await Post(Rpc(method, parameters), method).WaitAsync(TimeSpan.FromSeconds(30));

        Refused(answer);
        using var document = JsonDocument.Parse(answer.Text);
        Assert.Contains(
            document.RootElement.GetProperty("error").GetProperty("code").GetInt32(), new[] { -32602, -32700 });
    }
}
