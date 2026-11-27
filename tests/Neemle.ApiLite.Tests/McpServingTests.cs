using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpServingTests
{
    private static readonly IReadOnlyDictionary<string, string> NoSchemas = new Dictionary<string, string>(StringComparer.Ordinal);

    public static TheoryData<string, string?, string?> IdKinds => new()
    {
        { "{\"jsonrpc\":\"2.0\"}", null, null },
        { "{\"id\":\"abc\"}", "\"abc\"", "\"abc\"" },
        { "{\"id\":42}", "42", "42" },
        { "{\"id\":null}", "null", null },
        { "{\"id\":true}", "true", null },
        { "{\"id\":{\"a\":1}}", "{\"a\":1}", null },
        { "{\"id\":[1,2]}", "[1,2]", null },
        { "[{\"id\":1}]", null, null },
        { "42", null, null },
    };

    [Theory(DisplayName = "McpRpcId echoes any present id raw on the permissive arm, keeps string and number only on the scalar arm, and reads nothing from a non-object")]
    [MemberData(nameof(IdKinds))]
    public void The_id_reader_returns_the_raw_id_text_for_each_arm(string json, string? permissive, string? scalarOnly)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(permissive, McpRpcId.Read(doc.RootElement, scalarOnly: false));
        Assert.Equal(scalarOnly, McpRpcId.Read(doc.RootElement, scalarOnly: true));
    }

    [Fact(DisplayName = "tools/list renders an argument without a schema node from its type and hint, and omits properties and required when a tool declares no argument")]
    public void The_tools_list_renders_plain_arguments_exactly()
    {
        var rendered = McpToolsListJson.Render(
            [new("thing.read", "read one thing", [new("id", "string", true, "the id")]), new("thing.count", "count", [])],
            NoSchemas);

        Assert.Equal(
            "{\"tools\":[{\"name\":\"thing.read\",\"description\":\"read one thing\",\"inputSchema\":"
            + "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\",\"description\":\"the id\"}}"
            + ",\"required\":[\"id\"]}},{\"name\":\"thing.count\",\"description\":\"count\",\"inputSchema\":{\"type\":\"object\"}}]}",
            rendered);
    }

    [Fact(DisplayName = "tools/list publishes a schema node verbatim, without adding the hint a second time, and appends a declared output schema")]
    public void The_tools_list_carries_schema_nodes_and_output_schemas()
    {
        var node = "\"type\":\"object\",\"additionalProperties\":{\"type\":\"string\"},\"description\":\"a free-form map\"";
        var rendered = McpToolsListJson.Render(
            [new("thing.update", "update", [new("fields", "object", false, "a free-form map", Schema: node)])],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["thing.update"] = "{\"type\":\"object\"}" });

        Assert.Contains("\"fields\":{" + node + "}", rendered, StringComparison.Ordinal);
        Assert.Contains(",\"outputSchema\":{\"type\":\"object\"}}", rendered, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(rendered);
        Assert.ThrowsAny<JsonException>(() => McpToolsListJson.Render(
            [new("thing.update", "update", [])],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["thing.update"] = "{not json" }));
    }

    private static readonly McpToolIndex Index = new(
    [
        new("thing.update", "update",
        [
            new("id", "string", true, null),
            new("count", "integer", false, null),
            new("fields", "object", false, null, AllowsObjectValues: false),
        ]),
        new("thing.find", "find",
        [
            new("key", "string", false, null, GroupRequired: true, SatisfiedBy: ["slug"]),
            new("slug", "string", false, null),
        ]),
    ]);

    public static TheoryData<string, string, string> ShapeOrder => new()
    {
        { "thing.update", """{"id":"a","id":"b","other":1}""", "more than once" },
        { "thing.update", """{"id":"a","other":1,"count":"x"}""", "Unknown argument" },
        { "thing.update", """{"count":true}""", "Wrong type for argument" },
        { "thing.update", """{"count":1}""", "Missing required argument" },
        { "thing.find", "{}", "Missing required argument" },
    };

    [Theory(DisplayName = "the shape checks run in one order — duplicates, unknown names, kinds, required, required groups — so a call breaking two rules always gets the earlier refusal")]
    [MemberData(nameof(ShapeOrder))]
    public void The_shape_checks_refuse_in_order(string tool, string arguments, string expected)
    {
        using var doc = JsonDocument.Parse(arguments);

        Assert.Contains(expected, Index.ValidateShape(tool, doc.RootElement), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the value checks are separate from the shape checks, and neither refuses a well-formed call or a tool the index does not know")]
    public void The_value_checks_follow_the_shape_checks()
    {
        using var fraction = JsonDocument.Parse("""{"id":"a","count":1.5}""");
        using var good = JsonDocument.Parse("""{"id":"a","count":2}""");

        Assert.Null(Index.ValidateShape("thing.update", fraction.RootElement));
        Assert.Contains("Unusable numeric argument", Index.ValidateValues("thing.update", fraction.RootElement), StringComparison.Ordinal);
        Assert.Null(Index.ValidateShape("thing.update", good.RootElement) ?? Index.ValidateValues("thing.update", good.RootElement));
        Assert.Null(Index.ValidateShape("unknown.tool", fraction.RootElement) ?? Index.ValidateValues("unknown.tool", fraction.RootElement));
        Assert.Equal(["count", "fields", "id", "key", "slug"], Index.Vocabulary.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string?, string, string> Routes => new()
    {
        { "initialize", "1", "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"n\",\"version\":\"v\"},\"instructions\":\"say \\\"hi\\\"\"}}" },
        { "ping", "2", "{\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{}}" },
        { "notifications/initialized", "3", "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":{}}" },
        { "notifications/initialized", "null", "" },
        { "tools/list", "4", "{\"jsonrpc\":\"2.0\",\"id\":4,\"result\":{\"tools\":[]}}" },
        { "tools/call", "5", "called" },
        { "resources/list", "6", "{\"jsonrpc\":\"2.0\",\"id\":6,\"error\":{\"code\":-32601,\"message\":\"Method not found: resources/list\"}}" },
    };

    [Theory(DisplayName = "the JSON-RPC router answers each MCP method and refuses an unknown one with -32601")]
    [MemberData(nameof(Routes))]
    public async Task The_router_answers_each_method(string? method, string id, string expected)
    {
        var answer = await McpJsonRpc.Route(
            method, id, () => McpJsonRpc.InitializeResult("n", "v", "say \"hi\""), () => "{\"tools\":[]}",
            () => Task.FromResult("called"));

        Assert.Equal(expected, answer);
    }

    [Fact(DisplayName = "initialize omits instructions when the server declares none")]
    public void Initialize_without_instructions() =>
        Assert.Equal(
            "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"n\",\"version\":\"v\"}}",
            McpJsonRpc.InitializeResult("n", "v", null));

    [Theory(DisplayName = "the endpoint answers a body that is not JSON with -32700 and a JSON body that is not an object with -32600, without calling the router")]
    [InlineData("{not json", -32700)]
    [InlineData("[1]", -32600)]
    public async Task Malformed_requests_are_refused_before_routing(string body, int code)
    {
        var routed = false;
        var result = await McpJsonRpc.ServeAsync(Context(body), (_, _, _) => { routed = true; return Task.FromResult(""); });

        Assert.False(routed);
        var text = Assert.IsType<ContentHttpResult>(result).ResponseContent!;
        Assert.Contains($"\"code\":{code}", text, StringComparison.Ordinal);
        Assert.Contains("\"id\":null", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a request with an id is routed with its raw id, reported to the caller and answered as JSON")]
    public async Task A_request_is_answered_with_its_id()
    {
        string? seen = null;
        var result = await McpJsonRpc.ServeAsync(
            Context("""{"jsonrpc":"2.0","id":"x","method":"ping"}"""),
            (method, _, id) => Task.FromResult(method + " " + id),
            id => seen = id);

        var content = Assert.IsType<ContentHttpResult>(result);
        Assert.Equal("ping \"x\"", content.ResponseContent);
        Assert.Equal("application/json", content.ContentType);
        Assert.Equal("\"x\"", seen);
    }

    [Fact(DisplayName = "a notification is still routed, its failure is swallowed, and the endpoint answers 202 with no body")]
    public async Task A_notification_is_routed_and_answered_202()
    {
        string? routedId = null;
        string? seen = null;
        var result = await McpJsonRpc.ServeAsync(
            Context("""{"jsonrpc":"2.0","method":"tools/call"}"""),
            (_, _, id) => { routedId = id; throw new InvalidOperationException("boom"); },
            id => seen = id);

        Assert.Equal(StatusCodes.Status202Accepted, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
        Assert.Equal("null", routedId);
        Assert.Null(seen);
    }

    private static DefaultHttpContext Context(string body)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return ctx;
    }
}

public sealed class McpMarkupLeakGateTests
{
    private const string Wrapper = "<par" + "ameter name=\"criteria\">";
    private const string CloseDescription = "</des" + "cription>";
    private const string CloseInvoke = "</in" + "voke>";
    private const string CloseNote = "</no" + "te>";
    private const string Prose = "The tools list the titles well. What no tool returns is the CONTENT.";

    private static readonly string[] Declared = ["criteria", "description", "id", "note", "summary", "title"];

    private static string? Scan(string value) => McpMarkupLeakGate.Scan(value, Declared);

    private static string Open(string element) => "<" + element + ">";
    private static string Close(string element) => "</" + element + ">";

    [Fact(DisplayName = "a body carrying a captured tool-call tail is refused, and the same characters in a code span or a fence are accepted")]
    public void The_wrapper_arm_refuses_a_payload_and_accepts_a_quotation()
    {
        var leak = Prose + CloseDescription + "\n" + Wrapper + "AC1 the body comes back.\n" + "</par" + "ameter>\n" + CloseInvoke;

        Assert.NotNull(Scan(leak));
        Assert.Null(Scan($"{Prose}\n\nThe fragment is `{Wrapper}`, which is how the leak announces itself."));
        Assert.Null(Scan($"{Prose}\n\n```\n{leak}\n```\n\nThat block is quoted."));
    }

    [Fact(DisplayName = "an unbalanced close tag is refused only when it names a declared argument, and accepted when quoted or opened earlier in the body")]
    public void The_close_tag_arm_reads_the_declared_vocabulary()
    {
        Assert.NotNull(Scan(Prose + CloseNote));
        Assert.Null(McpMarkupLeakGate.Scan(Prose + CloseNote, ["projectId", "limit"]));
        Assert.Null(Scan($"{Prose} Items leak `{CloseNote}` sometimes."));
        Assert.Null(Scan($"{Prose} The comment reads <sum" + "mary>what it does</sum" + "mary>."));
        Assert.NotNull(Scan($"{Prose} and then </sum" + "mary>"));
        Assert.Equal(Close("summary"), McpMarkupLeakGate.Scan("<summaryx " + Close("summary"), ["summary"]));
    }

    [Fact(DisplayName = "neither arm is redundant: the wrapper arm needs no vocabulary and the close-tag arm catches a leak with no wrapper")]
    public void Both_arms_are_load_bearing()
    {
        var element = McpMarkupLeakGate.WrapperElements[0];

        Assert.Null(McpMarkupLeakGate.Scan(Prose + CloseNote, []));
        Assert.NotNull(McpMarkupLeakGate.Scan(Prose + "\n" + Wrapper + "AC1.", []));
        Assert.Equal(Open(element), McpMarkupLeakGate.Scan("text " + Open(element) + " tail", []));
        Assert.Equal(Close(element), McpMarkupLeakGate.Scan("text " + Close(element), []));
        Assert.Equal("<" + McpMarkupLeakGate.HarnessNamespace + element + ">",
            McpMarkupLeakGate.Scan("text <" + McpMarkupLeakGate.HarnessNamespace + element + ">", []));
    }

    [Fact(DisplayName = "an unclosed fence masks what follows it, CRLF reads as LF, and an unpaired backtick masks nothing")]
    public void Fences_line_endings_and_stray_backticks()
    {
        var leak = "prose" + CloseDescription + "\r\n" + Wrapper + "AC1.\r\n" + "</par" + "ameter>";

        Assert.Null(Scan($"{Prose}\n\n```\n{CloseInvoke}\nthe fence was never closed"));
        Assert.NotNull(Scan(leak));
        Assert.Null(Scan("prose\r\n\r\n```\r\n" + leak + "\r\n```\r\n\r\ndone"));
        Assert.Null(Scan("prose and `" + CloseDescription + "` inline\r\n"));
        Assert.NotNull(Scan("a stray ` backtick, then " + CloseDescription));
        Assert.Null(Scan(""));
    }

    [Fact(DisplayName = "Validate reads only the string arguments the host calls prose, and its refusal names the argument and the one-edit fix")]
    public void Validate_reads_prose_arguments_and_names_the_fix()
    {
        var body = JsonSerializer.Serialize(Prose + CloseDescription);
        using var doc = JsonDocument.Parse($$"""{"id":{{body}},"summary":{{body}},"count":3}""");
        var refusal = McpMarkupLeakGate.Validate("thing.update", Declared, doc.RootElement, name => name == "summary");

        Assert.NotNull(refusal);
        Assert.Contains("'summary' carries", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("'id' carries", refusal, StringComparison.Ordinal);
        Assert.Contains("nothing was written", refusal, StringComparison.Ordinal);
        Assert.Contains("inline code span or a fenced code block", refusal, StringComparison.Ordinal);
        Assert.Null(McpMarkupLeakGate.Validate("thing.update", Declared, doc.RootElement, _ => false));
    }
}
