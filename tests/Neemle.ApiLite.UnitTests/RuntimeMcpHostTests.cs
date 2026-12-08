using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the MCP host, its JSON-RPC router and the tool index called directly through a
// subclass that exposes the protected members.
[Trait("Layer", "Unit")]
public sealed class RuntimeMcpHostTests
{
    private sealed class Host : McpHost
    {
        internal IReadOnlyList<McpToolSpec>? Tools;
        internal IReadOnlyDictionary<string, string>? Schemas;
        internal Func<string, string, Guid, Task<string>?>? Handler;

        protected override IReadOnlyList<McpToolSpec> Catalogue => Tools ?? base.Catalogue;

        protected override IReadOnlyDictionary<string, string> OutputSchemas => Schemas ?? base.OutputSchemas;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Handler is null ? base.Dispatch(name, services, caller, id, userId, arguments) : Handler(name, id, userId);

        internal Task<string>? BaseDispatch(string name) =>
            base.Dispatch(name, null!, new McpCaller(null), "1", Guid.Empty, default);

        internal Task BaseAudit() => base.Audit(new McpCaller(null), Guid.Empty, Guid.Empty, "e", Guid.Empty, "a");

        internal Task<string?> BaseAdmit(McpTenancyClass scope) =>
            base.AdmitTenancy(null!, "1", Guid.Empty, scope, null, null, null, null);

        internal IReadOnlyList<McpToolSpec> BaseCatalogue => base.Catalogue;

        internal IReadOnlyDictionary<string, string> BaseSchemas => base.OutputSchemas;
    }

    private static readonly McpToolSpec Tool = new("t.go", "go \"now\"",
    [
        new McpToolArgumentSpec("id", "string", true, "the id"),
        new McpToolArgumentSpec("n", "integer", false, null),
    ]);

    // The message text of a tool answer, decoded: the writer escapes the apostrophe.
    private static string Text(string answer) =>
        JsonDocument.Parse(answer).RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text")
            .GetString()!;

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static Task<string> Answer(Host host, string? method, string request, McpCaller? caller = null) =>
        host.AnswerAsync(method, Json(request), "1", caller ?? new McpCaller(null), null!, new ApiLiteOptions());

    [Fact(DisplayName = "a host with no catalogue publishes none, admits tenant-free tools only, dispatches nothing")]
    public async Task The_base_host_is_empty()
    {
        var host = new Host();

        Assert.Empty(host.BaseCatalogue);
        Assert.Empty(host.BaseSchemas);
        Assert.Null(host.BaseDispatch("t"));
        await host.BaseAudit();
        Assert.Null(await host.BaseAdmit(McpTenancyClass.TenantFree));
        var refusal = await host.BaseAdmit(McpTenancyClass.Bound);
        Assert.Contains("[McpTenancy(Bound)]", refusal);
        Assert.Contains("RuntimeMcpHostTests\\u002BHost", refusal);
        Assert.Contains("\"isError\":true", refusal);
    }

    [Fact(DisplayName = "initialize names the server and the version, with the instructions only when set")]
    public async Task Initialize_names_the_server()
    {
        var host = new Host();

        var bare = await Answer(host, "initialize", "{}");
        var told = await host.AnswerAsync(
            "initialize", Json("{}"), "1", new McpCaller(null), null!,
            new ApiLiteOptions { McpServerName = "srv", Version = "9", McpInstructions = "use \"it\"" });

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":\"2025-06-18\","
            + "\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"api\",\"version\":\"1.0.0\"}}}", bare);
        Assert.Contains(
            "\"serverInfo\":{\"name\":\"srv\",\"version\":\"9\"},\"instructions\":\"use \\\"it\\\"\"}", told);
    }

    [Fact(DisplayName = "ping, initialized and an unknown method are answered by the router")]
    public async Task The_router_answers_the_plain_methods()
    {
        var host = new Host();

        Assert.Equal(McpWire.Envelope("1", "{}"), await Answer(host, "ping", "{}"));
        Assert.Equal(McpWire.Envelope("1", "{}"), await Answer(host, "notifications/initialized", "{}"));
        Assert.Equal(
            McpWire.RpcError("1", -32601, "Method not found: nope"), await Answer(host, "nope", "{}"));
        Assert.Equal(
            McpWire.RpcError("1", -32601, "Method not found: "), await Answer(host, null, "{}"));
        Assert.Equal(
            McpWire.RpcError("null", -32601, "Method not found: "),
            await McpJsonRpc.Route(null, "null", () => "", () => "", () => Task.FromResult("x")));
        Assert.Equal(
            "",
            await McpJsonRpc.Route(
                "notifications/initialized", "null", () => "", () => "", () => Task.FromResult("x")));
    }

    [Fact(DisplayName = "tools/list renders the catalogue and the output schema of the tool that has one")]
    public async Task Tools_list_renders_the_catalogue()
    {
        var host = new Host
        {
            Tools = [Tool],
            Schemas = new Dictionary<string, string> { ["t.go"] = "{\"type\":\"object\"}" },
        };

        var list = await Answer(host, "tools/list", "{}");

        Assert.Equal(
            McpWire.Envelope("1", "{\"tools\":[{\"name\":\"t.go\",\"description\":\"go \\\"now\\\"\",\"inputSchema\":"
                + "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\",\"description\":\"the id\"},"
                + "\"n\":{\"type\":\"integer\"}},\"required\":[\"id\"]},\"outputSchema\":{\"type\":\"object\"}}]}"),
            list);
    }

    [Theory(DisplayName = "tools/call refuses a request with no object params, no string name or an unknown tool")]
    [InlineData("{}", -32602, "Invalid params: 'name' is required")]
    [InlineData("{\"params\":5}", -32602, "Invalid params: 'name' is required")]
    [InlineData("{\"params\":{\"arguments\":{}}}", -32602, "Invalid params: 'name' is required")]
    [InlineData("{\"params\":{\"name\":3}}", -32602, "Invalid params: 'name' is required")]
    [InlineData("{\"params\":{\"name\":\"zzz\"}}", -32601, "Unknown MCP tool: zzz")]
    public async Task A_call_without_a_known_tool_is_an_rpc_error(string request, int code, string message) =>
        Assert.Equal(
            McpWire.RpcError("1", code, message), await Answer(new Host { Tools = [Tool] }, "tools/call", request));

    [Fact(DisplayName = "a call that breaks the declared shape is refused before dispatch, structured")]
    public async Task A_shape_refusal_never_reaches_dispatch()
    {
        var dispatched = false;
        var host = new Host { Tools = [Tool], Handler = (_, _, _) => { dispatched = true; return null; } };

        var unknown = await Answer(
            host, "tools/call", "{\"params\":{\"name\":\"t.go\",\"arguments\":{\"id\":\"a\",\"zz\":1}}}");
        var missing = await Answer(host, "tools/call", "{\"params\":{\"name\":\"t.go\",\"arguments\":{}}}");
        var absent = await Answer(host, "tools/call", "{\"params\":{\"name\":\"t.go\"}}");

        Assert.False(dispatched);
        Assert.Contains("Unknown argument for tool 't.go': 'zz'", Text(unknown));
        Assert.Contains("Declared arguments: id, n.", Text(unknown));
        Assert.Contains("\"kind\":\"validation\"", unknown);
        Assert.Contains("Missing required argument for tool 't.go': 'id'", Text(missing));
        Assert.Contains("Missing required argument for tool 't.go': 'id'", Text(absent));
    }

    [Fact(DisplayName = "a valid call reaches dispatch with the caller's user id, or the empty id when it is no GUID")]
    public async Task A_valid_call_reaches_dispatch()
    {
        var seen = new List<(string Name, Guid User)>();
        var host = new Host
        {
            Tools = [Tool],
            Handler = (name, id, user) =>
            {
                seen.Add((name, user));
                return Task.FromResult(McpWire.ToolText(id, "done"));
            },
        };
        var user = Guid.NewGuid();
        const string request = "{\"params\":{\"name\":\"t.go\",\"arguments\":{\"id\":\"a\"}}}";

        var byGuid = await Answer(host, "tools/call", request, new McpCaller(user.ToString()));
        await Answer(host, "tools/call", request, new McpCaller("not a guid"));
        await Answer(host, "tools/call", request, new McpCaller(null));

        Assert.Equal(McpWire.ToolText("1", "done"), byGuid);
        Assert.Equal([("t.go", user), ("t.go", Guid.Empty), ("t.go", Guid.Empty)], seen);
    }

    [Fact(DisplayName = "a declared tool that nothing dispatches answers as an unknown tool")]
    public async Task A_declared_tool_without_a_handler_is_unknown()
    {
        var answer = await Answer(
            new Host { Tools = [Tool] }, "tools/call", "{\"params\":{\"name\":\"t.go\",\"arguments\":{\"id\":\"a\"}}}");

        Assert.Equal(McpWire.RpcError("1", -32601, "Unknown MCP tool: t.go"), answer);
    }

    [Fact(DisplayName = "a numeric or map value the contract refuses is refused before dispatch")]
    public async Task A_value_refusal_never_reaches_dispatch()
    {
        var spec = new McpToolSpec("t.m", "m", [new McpToolArgumentSpec("m", "object", false, null)]);
        var host = new Host { Tools = [spec], Handler = (_, _, _) => throw new InvalidOperationException() };

        var answer = await Answer(
            host, "tools/call", "{\"params\":{\"name\":\"t.m\",\"arguments\":{\"m\":{\"a\":{\"b\":1}}}}}");

        Assert.Contains("Non-scalar map value: ", answer);
    }

    [Fact(DisplayName = "the tool index publishes its tools, vocabulary, declared names, contracts and requirements")]
    public void The_tool_index_publishes_what_it_was_built_from()
    {
        var grouped = new McpToolSpec("t.g", "g",
        [
            new McpToolArgumentSpec("a", "string", false, null, GroupRequired: true, SatisfiedBy: ["b"]),
            new McpToolArgumentSpec("b", "string", false, null, GroupRequired: true, SatisfiedBy: ["a"]),
        ]);

        var index = new McpToolIndex([Tool, grouped]);

        Assert.Equal(2, index.Tools.Count);
        Assert.Equal(["a", "b", "id", "n"], index.Vocabulary.Order().ToArray());
        Assert.Equal(["id", "n"], index.Declared["t.go"].Order().ToArray());
        Assert.Equal("integer", index.Contracts["t.go"]["n"].DeclaredType);
        Assert.Equal(["id"], index.Required["t.go"].Select(r => r.Name).ToArray());
        Assert.False(index.Required.ContainsKey("t.g"));
        Assert.Equal(["a", "b"], index.RequiredGroups["t.g"].Select(r => r.Name).ToArray());
        Assert.False(index.RequiredGroups.ContainsKey("t.go"));
    }

    [Fact(DisplayName = "the tool index validates duplicates, unknown names, kinds, missing arguments and groups")]
    public void The_tool_index_validates_shape()
    {
        var grouped = new McpToolSpec("t.g", "g",
        [
            new McpToolArgumentSpec("a", "string", false, null, GroupRequired: true, SatisfiedBy: ["b"]),
            new McpToolArgumentSpec("b", "string", false, null, GroupRequired: true, SatisfiedBy: ["a"]),
        ]);
        var index = new McpToolIndex([Tool, grouped]);

        Assert.Contains("appear more than once", index.ValidateShape("t.go", Json("{\"id\":\"a\",\"id\":\"b\"}")));
        Assert.Contains("Unknown argument", index.ValidateShape("t.go", Json("{\"id\":\"a\",\"q\":1}")));
        Assert.Contains("Wrong type", index.ValidateShape("t.go", Json("{\"id\":5}")));
        Assert.Contains("Missing required argument", index.ValidateShape("t.go", Json("{}")));
        Assert.Contains("Missing required argument", index.ValidateShape("t.g", Json("{}")));
        Assert.Null(index.ValidateShape("t.go", Json("{\"id\":\"a\",\"n\":1}")));
        Assert.Null(index.ValidateShape("t.g", new McpArguments(Json("{\"b\":\"x\"}"))));
        Assert.Null(index.ValidateShape("other", Json("{}")));
    }

    [Fact(DisplayName = "the tool index validates values of a declared tool and none for an unknown tool")]
    public void The_tool_index_validates_values()
    {
        var spec = new McpToolSpec("t.m", "m", [new McpToolArgumentSpec("m", "object", false, null)]);
        var index = new McpToolIndex([spec]);

        Assert.Null(index.ValidateValues("zzz", Json("{\"m\":{\"a\":{}}}")));
        Assert.Null(index.ValidateValues("t.m", new McpArguments(Json("{\"m\":{\"a\":1}}"))));
        Assert.Contains(
            "Non-scalar map value",
            index.ValidateValues("t.m", new McpArguments(Json("{\"m\":{\"a\":[1]}}"))));
    }

    [Fact(DisplayName = "the tool list renders every kind of argument: schema, any with and without hint, typed")]
    public void The_tool_list_renders_every_kind_of_argument()
    {
        var spec = new McpToolSpec("t.k", "k",
        [
            new McpToolArgumentSpec("s", "string", false, null, Schema: "\"type\":\"string\",\"format\":\"uuid\""),
            new McpToolArgumentSpec("a", "any", false, "any thing"),
            new McpToolArgumentSpec("b", "any", false, null),
            new McpToolArgumentSpec("c", "boolean", true, "flag \"x\""),
            new McpToolArgumentSpec("d", "array", true, null),
        ]);

        var rendered = McpToolsListJson.Render(
            [spec, new McpToolSpec("t.n", "n", [])], new Dictionary<string, string>());

        Assert.Equal(
            "{\"tools\":[{\"name\":\"t.k\",\"description\":\"k\",\"inputSchema\":{\"type\":\"object\",\"properties\":{"
            + "\"s\":{\"type\":\"string\",\"format\":\"uuid\"},\"a\":{\"description\":\"any thing\"},\"b\":{},"
            + "\"c\":{\"type\":\"boolean\",\"description\":\"flag \\\"x\\\"\"},\"d\":{\"type\":\"array\"}},"
            + "\"required\":[\"c\",\"d\"]}},{\"name\":\"t.n\",\"description\":\"n\","
            + "\"inputSchema\":{\"type\":\"object\"}}]}",
            rendered);
    }

    [Fact(DisplayName = "the tool list refuses an output schema that is not JSON, and renders an empty catalogue")]
    public void The_tool_list_refuses_a_bad_output_schema()
    {
        Assert.Equal("{\"tools\":[]}", McpToolsListJson.Render([], new Dictionary<string, string>()));
        Assert.ThrowsAny<JsonException>(() => McpToolsListJson.Render(
            [Tool], new Dictionary<string, string> { ["t.go"] = "{not json" }));
    }

    private static async Task<(IResult Result, string? Id)> Serve(
        string body, Func<McpRequest, Task<string>>? answer = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        string? id = null;
        var result = await McpJsonRpc.ServeAsync(
            ctx, answer ?? (r => Task.FromResult(McpWire.Envelope(r.Id, "{\"m\":\"" + r.Method + "\"}"))), x => id = x);
        return (result, id);
    }

    private static string? Content(IResult result) =>
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult>(result).ResponseContent;

    private static string Text(IResult result) => Content(result)!;

    [Fact(DisplayName = "the endpoint answers -32700 for a body that is no JSON, -32600 for a value that is no object")]
    public async Task The_endpoint_refuses_what_is_not_a_request()
    {
        var parse = await Serve("{not json");
        var invalid = await Serve("[1]");

        Assert.Equal(McpWire.RpcError("null", -32700, "Parse error"), Text(parse.Result));
        Assert.Equal(McpWire.RpcError("null", -32600, "Invalid Request"), Text(invalid.Result));
        Assert.Null(parse.Id);
        Assert.Null(invalid.Id);
    }

    [Fact(DisplayName = "the endpoint answers a notification with 202 and swallows what the answer throws")]
    public async Task The_endpoint_accepts_a_notification()
    {
        var seen = new List<(string? Method, string Id)>();
        var quiet = await Serve("{\"method\":\"x\"}", r => { seen.Add((r.Method, r.Id)); return Task.FromResult(""); });
        var throwing = await Serve("{\"method\":\"x\"}", _ => throw new InvalidOperationException());

        Assert.Equal(202, Assert.IsAssignableFrom<IStatusCodeHttpResult>(quiet.Result).StatusCode);
        Assert.Equal(202, Assert.IsAssignableFrom<IStatusCodeHttpResult>(throwing.Result).StatusCode);
        Assert.Equal([("x", "null")], seen);
        Assert.Null(quiet.Id);
    }

    [Fact(DisplayName = "the endpoint answers a request with its raw id, reports the id, and reads no method as null")]
    public async Task The_endpoint_answers_a_request()
    {
        var withMethod = await Serve("{\"jsonrpc\":\"2.0\",\"id\":\"a\",\"method\":\"ping\"}");
        var withoutMethod = await Serve("{\"id\":4}");

        Assert.Equal(McpWire.Envelope("\"a\"", "{\"m\":\"ping\"}"), Text(withMethod.Result));
        Assert.Equal("\"a\"", withMethod.Id);
        Assert.Equal(McpWire.Envelope("4", "{\"m\":\"\"}"), Text(withoutMethod.Result));
        Assert.Equal("4", withoutMethod.Id);
    }

    [Fact(DisplayName = "a method that is not a string is an invalid request: it is answered, not thrown at")]
    public async Task A_non_string_method_is_an_invalid_request()
    {
        var served = await Serve("{\"id\":1,\"method\":5}");

        Assert.Equal(McpWire.RpcError("null", -32600, "Invalid Request"), Text(served.Result));
    }

    [Fact(DisplayName = "the router reads a tool call from the request, or answers that the name is required")]
    public async Task The_router_reads_the_tool_call()
    {
        var named = new McpRequest("tools/call", "3", Json("{\"params\":{\"name\":\"t\"}}"));
        var unnamed = new McpRequest("tools/call", "3", Json("{}"));

        Assert.Equal(
            "called t",
            await McpJsonRpc.Route(named, () => "", () => "", c => Task.FromResult("called " + c.Name)));
        Assert.Equal(
            McpWire.RpcError("3", -32602, McpJsonRpc.ToolNameRequired),
            await McpJsonRpc.Route(unnamed, () => "", () => "", _ => throw new InvalidOperationException()));
    }
}
