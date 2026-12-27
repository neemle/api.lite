// What this file shows
//   The --check mode: the demo calls its own server over HTTP, exactly as a client would, and prints one line per
//   chapter. Every line states what was sent and what came back; a mismatch prints FAILED and makes the run fail.
//   Nothing here is part of using the library; it is the demo proving itself.
//
// The routes: ItemsController is declared with the prefix "items", and every controller sits under the library's
//   default global prefix "/api/v1" (an assembly attribute [ApiRoutePrefix("...")] changes it). So the list is
//   GET /api/v1/items and one item is GET /api/v1/items/{id}.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Neemle.ApiLite;

namespace ApiLiteDemo;

public static class DemoCheck
{
    const string Items = "/api/v1/items";
    const string Caller = "/api/v1/caller";

    // The event type of chapter 14, declared in Program.cs.
    public const string ItemAdded = "items.added";

    public static async Task<bool> RunAsync(string baseUrl, IServiceProvider services)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var ok = true;

        // Chapter 1. REST: the [Post("")], [Get("{id}")] and [Get("")] actions of ItemsController.
        var created = await http.PostAsync(Items, Json("""{"name":"bolts","quantity":3}"""));
        var createdBody = await created.Content.ReadAsStringAsync();
        var id = created.StatusCode == HttpStatusCode.OK ? IdOf(createdBody) : null;
        var read = id is null ? null : await http.GetAsync($"{Items}/{id}");
        var readBody = read is null ? "" : await read.Content.ReadAsStringAsync();
        var list = await http.GetAsync(Items);
        var listBody = await list.Content.ReadAsStringAsync();
        ok &= Report(1, "REST create, read and list",
            id is not null && read?.StatusCode == HttpStatusCode.OK && readBody.Contains("\"bolts\"")
            && list.StatusCode == HttpStatusCode.OK && listBody.Contains(id),
            $"POST {Items} -> {(int)created.StatusCode}, GET {Items}/{{id}} -> {(read is null ? "not sent" : ((int)read.StatusCode).ToString())}, "
            + $"GET {Items} -> {(int)list.StatusCode} with {(id is not null && listBody.Contains(id) ? "the item" : "no item")}");

        // Chapter 2. Outcomes: Check() refuses a blank name with Outcome.Invalid, and an unknown id is Outcome.NotFound.
        var invalid = await http.PostAsync(Items, Json("""{"name":"","quantity":1}"""));
        var invalidBody = await invalid.Content.ReadAsStringAsync();
        var missing = await http.GetAsync($"{Items}/{Guid.NewGuid()}");
        ok &= Report(2, "refusals map to HTTP statuses",
            invalid.StatusCode == HttpStatusCode.BadRequest && invalidBody.Contains("name is required")
            && missing.StatusCode == HttpStatusCode.NotFound,
            $"blank name -> {(int)invalid.StatusCode} {invalidBody}, unknown id -> {(int)missing.StatusCode}");

        // Chapter 3. OpenAPI: the generated paths include the routes of the controller and the [ApiParam] descriptions.
        var openapi = await http.GetStringAsync("/openapi.json");
        string[] expected = [$"\"{Items}\"", $"\"{Items}/{{id}}\"", "\"item id\"", "\"NewItem\""];
        var absent = expected.Where(e => !openapi.Contains(e, StringComparison.Ordinal)).ToList();
        ok &= Report(3, "OpenAPI document", absent.Count == 0,
            absent.Count == 0
                ? $"GET /openapi.json has the paths {Items} and {Items}/{{id}}, the \"item id\" parameter description and the NewItem body schema"
                : "GET /openapi.json lacks " + string.Join(", ", absent) + ": " + openapi);

        // Chapter 4. MCP: JSON-RPC over POST /mcp, served by MapApiLite through DemoMcp. tools/list returns the [McpTool]
        // declarations, tools/call runs one. The demo registers an IAuthenticator, so every MCP call carries the token too.
        var anonymous = await http.PostAsync("/mcp", Json("""{"jsonrpc":"2.0","id":0,"method":"tools/list"}"""));
        http.DefaultRequestHeaders.Authorization = new("Bearer", DemoAuthenticator.Token);
        var init = await Rpc(http, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        var tools = await Rpc(http, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var call = await Rpc(http, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"items.list","arguments":{}}}""");
        ok &= Report(4, "MCP initialize, tools/list and tools/call",
            anonymous.StatusCode == HttpStatusCode.Unauthorized && init.Contains("\"serverInfo\"") && tools.Contains("\"items.list\"") && tools.Contains("\"items.create\"")
            && !tools.Contains("\"items.replace\"") && call.Contains("bolts x3")
            && call.Contains("\"structuredContent\":{\"count\":1,\"names\":[\"bolts\"]}"),
            "without a token -> " + (int)anonymous.StatusCode + "; tools: items.list, items.get, items.create (the REST-only actions are no tools); items.list answers \"bolts x3\" "
            + "and the structuredContent its typed Summary returns, {\"count\":1,\"names\":[\"bolts\"]}");

        // Chapter 5. Authentication: DELETE is [Authorize]. Without a token the generated endpoint answers 401 before the
        // action runs; with the token of Auth.cs it runs and answers 200 with the removed item.
        using var unsigned = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var denied = id is null ? null : await unsigned.DeleteAsync($"{Items}/{id}");
        var removed = id is null ? null : await http.DeleteAsync($"{Items}/{id}");
        ok &= Report(5, "[Authorize] needs the IAuthenticator's caller",
            denied?.StatusCode == HttpStatusCode.Unauthorized && removed?.StatusCode == HttpStatusCode.OK,
            $"DELETE {Items}/{{id}} without a token -> {(denied is null ? "not sent" : ((int)denied.StatusCode).ToString())}, "
            + $"with the token -> {(removed is null ? "not sent" : ((int)removed.StatusCode).ToString())}");

        // Chapter 6. Fail closed: the same application built WITHOUT an IAuthenticator. The library has no default for it,
        // so MapApiLite() refuses to start and names the missing service and the action that needs it.
        var bare = WebApplication.CreateSlimBuilder();
        bare.Logging.ClearProviders();
        bare.Services.AddApiLite();
        bare.Services.AddSingleton<ItemStore>();
        bare.Services.AddSingleton<FieldRegistry>();
        await using var unstartable = bare.Build();
        string? refusal = null;
        try { unstartable.MapApiLite(); }
        catch (InvalidOperationException e) { refusal = e.Message; }
        ok &= Report(6, "a missing IAuthenticator stops the start-up",
            refusal is not null && refusal.Contains("Neemle.ApiLite.IAuthenticator", StringComparison.Ordinal)
            && refusal.Contains("ItemsController.Remove", StringComparison.Ordinal),
            refusal is null ? "MapApiLite() started without an IAuthenticator" : "MapApiLite() refused: " + refusal.Replace("\n", " "));

        ok &= await DynamicFieldsAsync(http);
        ok &= await ProvidersAsync();
        ok &= await ModernMcpAsync(http, services);
        return ok;
    }

    // Chapters 12 to 14. The modern MCP era (revision 2026-07-28) on the same POST /mcp; the chapters above speak the
    // legacy era, which is unchanged: server/discover, a listening stream that is told of a tool the application adds
    // at run time (IMcpToolRegistry), and a poll of an event type of the demo. Each call names its revision and its
    // method in headers, and what it calls where that has a name.
    static async Task<bool> ModernMcpAsync(HttpClient http, IServiceProvider services)
    {
        var discovery = await ModernAsync(http, "server/discover", null, """{"jsonrpc":"2.0","id":20,"method":"server/discover"}""");
        var ok = Step(12, "MCP 2026-07-28 server/discover",
            discovery.Contains("\"2026-07-28\"") && discovery.Contains("\"tools\":{\"listChanged\":true}")
            && discovery.Contains("\"io.modelcontextprotocol/events\""),
            "the server declares revision 2026-07-28, tools with listChanged and the events extension");

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listen = Modern("subscriptions/listen", null,
            """{"jsonrpc":"2.0","id":21,"method":"subscriptions/listen","params":{"notifications":{"toolsListChanged":true}}}""");
        listen.Headers.Add("Accept", "text/event-stream");
        var acknowledged = "";
        var changed = "";
        var pong = "";
        try
        {
            using var stream = await http.SendAsync(listen, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            using var lines = new StreamReader(await stream.Content.ReadAsStreamAsync(deadline.Token));
            acknowledged = await NextMessageAsync(lines, deadline.Token);
            services.GetRequiredService<IMcpToolRegistry>().Add(new McpRuntimeTool(
                new McpToolSpec("demo.ping", "answers pong", []), null, new McpToolSecurity(McpToolAccess.Authenticated),
                invocation => Task.FromResult(McpWire.ToolText(invocation.RpcId, "pong"))));
            changed = await NextMessageAsync(lines, deadline.Token);
            pong = await ModernAsync(http, "tools/call", "demo.ping",
                """{"jsonrpc":"2.0","id":22,"method":"tools/call","params":{"name":"demo.ping","arguments":{}}}""");
        }
        catch (Exception)
        {
            // A registry call or a request that throws, or a message that does not come, fails the step below.
        }

        ok &= Step(13, "subscriptions/listen is told of a tool added at run time",
            acknowledged.Contains("notifications/subscriptions/acknowledged")
            && changed.Contains("notifications/tools/list_changed") && pong.Contains("pong"),
            "the stream is acknowledged, IMcpToolRegistry adds demo.ping, the stream receives "
            + "notifications/tools/list_changed and demo.ping answers \"pong\"");

        var polled = false;
        try
        {
            var before = await ModernAsync(http, "events/poll", ItemAdded,
                """{"jsonrpc":"2.0","id":23,"method":"events/poll","params":{"name":"items.added","cursor":null}}""");
            // Without a cursor there is nothing to poll from.
            if (CursorOf(before) is { } cursor)
            {
                using var data = JsonDocument.Parse("""{"name":"anchors"}""");
                await services.GetRequiredService<IMcpEventSource>()
                    .PublishAsync(new McpEventPublication(ItemAdded, data.RootElement.Clone()));
                var after = await ModernAsync(http, "events/poll", ItemAdded,
                    """{"jsonrpc":"2.0","id":24,"method":"events/poll","params":{"name":"items.added","cursor":"""
                    + "\"" + cursor + "\"}}");
                polled = before.Contains("\"events\":[]") && after.Contains("\"name\":\"items.added\"")
                    && after.Contains("\"data\":{\"name\":\"anchors\"}");
            }
        }
        catch (Exception)
        {
            // A poll or a publish that throws fails the step below.
        }

        ok &= Step(14, "events/poll reads what the application published", polled,
            "a poll from now answers no event; after IMcpEventSource publishes, the poll from its cursor answers "
            + "items.added with {\"name\":\"anchors\"}");

        return ok;
    }

    static HttpRequestMessage Modern(string method, string? name, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = Json(WithMeta(body)) };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", method);
        if (name is not null) request.Headers.Add("Mcp-Name", name);
        return request;
    }

    // Revision 2026-07-28: every request names its protocol version and the client's capabilities under params._meta.
    static string WithMeta(string body)
    {
        var message = JsonNode.Parse(body)!.AsObject();
        if (message["params"] is not JsonObject parameters) message["params"] = parameters = new JsonObject();
        parameters["_meta"] = new JsonObject
        {
            ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
            ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
        };
        return message.ToJsonString();
    }

    static async Task<string> ModernAsync(HttpClient http, string method, string? name, string body)
    {
        using var request = Modern(method, name, body);
        using var response = await http.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }

    // The next message of a server-sent event stream; event names and keep-alive comments are passed over.
    static async Task<string> NextMessageAsync(StreamReader lines, CancellationToken cancellationToken)
    {
        while (await lines.ReadLineAsync(cancellationToken) is { } line)
            if (line.StartsWith("data: ", StringComparison.Ordinal)) return line["data: ".Length..];
        return "";
    }

    static string? CursorOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return Walk(doc.RootElement, "result", "cursor") is { ValueKind: JsonValueKind.String } cursor
                ? cursor.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static bool Step(int chapter, string title, bool passed, string detail) =>
        Report(chapter, title, passed, (passed ? "PASS " : "") + detail);

    // Chapters 10 and 11. The same application on a second host with two providers on each surface (DemoProviders in
    // Auth.cs): what the OpenAPI document declares, which credential each surface serves and which it refuses.
    static async Task<bool> ProvidersAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        DemoProviders.Configure(builder.Services);
        builder.Services.AddSingleton<ItemStore>();
        builder.Services.AddSingleton<FieldRegistry>();
        await using var app = builder.Build();
        app.MapApiLite();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        using var openapi = JsonDocument.Parse(await http.GetStringAsync("/openapi.json"));
        var declared = Walk(openapi.RootElement, "components", "securitySchemes") is { } schemes
            ? schemes.EnumerateObject().Select(s => s.Name).Order(StringComparer.Ordinal).ToList()
            : [];
        var used = openapi.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .SelectMany(operation => Walk(operation.Value, "security") is { } security
                ? security.EnumerateArray()
                : Enumerable.Empty<JsonElement>())
            .SelectMany(requirement => requirement.EnumerateObject().Select(s => s.Name))
            .Distinct().Order(StringComparer.Ordinal).ToList();
        var ok = Secured(10, "the OpenAPI document declares every security scheme it references",
            declared.SequenceEqual(["bearer", "pat"]) && used.SequenceEqual(declared),
            $"declared {string.Join(", ", declared)}; referenced {string.Join(", ", used)}");

        var patRest = await DeleteAs(http, DemoProviders.Pat);
        var bearerRest = await DeleteAs(http, DemoAuthenticator.Token);
        var anonymousRest = await DeleteAs(http, null);
        ok &= Secured(10, "REST serves a personal access token and a bearer token, and refuses no credential",
            patRest == HttpStatusCode.OK && bearerRest == HttpStatusCode.OK && anonymousRest == HttpStatusCode.Unauthorized,
            $"DELETE {Items}/{{id}} -> token {(int)patRest}, bearer {(int)bearerRest}, none {(int)anonymousRest}");

        var patMcp = await CallAs(http, DemoProviders.Pat);
        var ssoMcp = await CallAs(http, DemoProviders.Sso);
        var anonymousMcp = await CallAs(http, null);
        ok &= Secured(10, "MCP serves a personal access token and a delegated bearer token, and refuses no credential",
            patMcp is (HttpStatusCode.OK, true) && ssoMcp is (HttpStatusCode.OK, true)
            && anonymousMcp.Status == HttpStatusCode.Unauthorized,
            $"tools/call items.list -> token {(int)patMcp.Status}, delegated {(int)ssoMcp.Status}, none {(int)anonymousMcp.Status}");

        var seenRest = await AnswerAs(http, new HttpRequestMessage(HttpMethod.Get, Caller), DemoProviders.Pat);
        var seenMcp = Text(await AnswerAs(http, new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"caller.token","arguments":{}}}"""),
        }, DemoProviders.Pat));
        ok &= Secured(10, "[CurrentPat] is null on REST and holds what the application's mapper made of the token on MCP",
            seenRest == """{"token":"none"}""" && seenMcp == "token demo-pat-1",
            $"with the personal access token, GET {Caller} -> {seenRest}; tools/call caller.token -> \"{seenMcp}\"");

        var restOnly = await CallAs(http, DemoAuthenticator.Token);
        var mcpOnly = await DeleteAs(http, DemoProviders.Sso);
        ok &= Secured(11, "a credential of one surface's list is refused on the other",
            restOnly.Status == HttpStatusCode.Unauthorized && mcpOnly == HttpStatusCode.Unauthorized,
            $"REST-only bearer on MCP -> {(int)restOnly.Status}, MCP-only delegated token on REST -> {(int)mcpOnly}");

        await app.StopAsync();
        return ok;
    }

    // Creates an item (a public action) and deletes it, an [Authorize] action, with the given bearer credential.
    static async Task<HttpStatusCode> DeleteAs(HttpClient http, string? credential)
    {
        var made = await http.PostAsync(Items, Json("""{"name":"nuts","quantity":1}"""));
        var id = IdOf(await made.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Items}/{id}");
        if (credential is not null) request.Headers.Authorization = new("Bearer", credential);
        using var response = await http.SendAsync(request);
        return response.StatusCode;
    }

    // The body answered to one request made with the given bearer credential.
    static async Task<string> AnswerAs(HttpClient http, HttpRequestMessage request, string credential)
    {
        using (request)
        {
            request.Headers.Authorization = new("Bearer", credential);
            using var response = await http.SendAsync(request);
            return await response.Content.ReadAsStringAsync();
        }
    }

    // The status of one tools/call, and whether the tool served it: a JSON-RPC error and a tool error come with 200 too.
    static async Task<(HttpStatusCode Status, bool Served)> CallAs(HttpClient http, string? credential)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = Json("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"items.list","arguments":{}}}"""),
        };
        if (credential is not null) request.Headers.Authorization = new("Bearer", credential);
        using var response = await http.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.OK) return (response.StatusCode, false);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var served = Walk(reply.RootElement, "result", "content") is not null
            && Walk(reply.RootElement, "result", "isError") is not { ValueKind: JsonValueKind.True };
        return (response.StatusCode, served);
    }

    static bool Secured(int chapter, string title, bool passed, string detail) =>
        Report(chapter, "[SEC][UC-029] " + title, passed, (passed ? "PASS " : "") + detail);

    // Chapters 7 and 8. Fields defined at run time (Fields.cs): NewItem.Fields is the [McpConfiguredMap] container.
    static async Task<bool> DynamicFieldsAsync(HttpClient http)
    {
        var ok = true;

        // Chapter 7. Two fields are defined over REST. The generated documents were written at build time, before any
        // field existed, so they declare the CONTAINER (an object whose values are scalars) and list no key; the
        // generated OpenApi class names the JSON pointer where an application would splice its own keys in, and the
        // fields.list tool is the channel that tells an MCP caller which keys exist now.
        var color = await http.PostAsync(Fields, Json("""{"key":"color","kind":"text"}"""));
        var weight = await http.PostAsync(Fields, Json("""{"key":"weight","kind":"number"}"""));
        using var openapi = JsonDocument.Parse(await http.GetStringAsync("/openapi.json"));
        var restNode = Walk(openapi.RootElement, "components", "schemas", "NewItem", "properties", "fields");
        using var tools = JsonDocument.Parse(await Rpc(http, """{"jsonrpc":"2.0","id":7,"method":"tools/list"}"""));
        var create = tools.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .FirstOrDefault(t => t.GetProperty("name").GetString() == "items.create");
        var mcpNode = create.ValueKind == JsonValueKind.Object ? Walk(create, "inputSchema", "properties", "fields") : null;
        var listed = await Rpc(http, """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"fields.list","arguments":{}}}""");
        var pointer = Neemle.ApiLite.Generated.ApiLiteDemoOpenApi.ConfiguredMaps;
        var keyListed = openapi.RootElement.GetRawText().Contains("\"color\"") || tools.RootElement.GetRawText().Contains("\"color\"");
        ok &= Report(7, "fields defined at run time, declared as one container",
            color.StatusCode == HttpStatusCode.OK && weight.StatusCode == HttpStatusCode.OK
            && ScalarContainer(restNode) && ScalarContainer(mcpNode) && !keyListed
            && Described(mcpNode).StartsWith(DemoMapProse + " ") && Described(restNode).StartsWith("The keys of this object are configured at run time")
            && pointer.Contains("/components/schemas/NewItem/properties/fields") && listed.Contains("color: text") && listed.Contains("weight: number"),
            $"POST {Fields} color (text), weight (number) -> {(int)color.StatusCode}, {(int)weight.StatusCode}; "
            + $"NewItem.fields in /openapi.json -> {Shape(restNode)}; items.create argument fields in tools/list -> {Shape(mcpNode)}; "
            + $"MCP prose \"{First(Described(mcpNode))}\"; OpenAPI prose \"{First(Described(restNode))}\"; "
            + $"{(keyListed ? "a key IS listed" : "neither lists a key")}; splice point {pointer}; fields.list answers \"{Text(listed).Replace("\n", ", ")}\"");

        // Chapter 7, continued. An application that wants the keys in its OpenAPI document expands the container itself
        // (FieldsOpenApi in Fields.cs): every generated byte stays, and the container lists the keys defined now.
        using var expanded = JsonDocument.Parse(await http.GetStringAsync(FieldsOpenApi.Path));
        var expandedNode = Walk(expanded.RootElement, "components", "schemas", "NewItem", "properties", "fields");
        var item = expandedNode is { } expandedFields && expandedFields.TryGetProperty("anyOf", out var anyOf) ? anyOf[0] : default;
        var colorType = item.ValueKind == JsonValueKind.Object ? Walk(item, "properties", "color")?.GetProperty("type").GetString() : null;
        var weightType = item.ValueKind == JsonValueKind.Object ? Walk(item, "properties", "weight")?.GetProperty("type").GetString() : null;
        ok &= Report(7, "the container expanded to the keys defined now",
            colorType == "string" && weightType == "number",
            $"GET {FieldsOpenApi.Path} NewItem.fields lists color as {colorType ?? "nothing"} and weight as {weightType ?? "nothing"}");

        // Chapter 8. A value round-trips over both surfaces, and a refusal comes back on both. The value check against
        // the field definitions is the application's (FieldRegistry.Check, an Outcome.Invalid); the MCP argument check
        // that a configured value is a scalar runs in McpHost before the tool is dispatched, and refuses before the action runs; the generated REST endpoint runs the same value check on the body.
        var restMade = await http.PostAsync(Items, Json("""{"name":"paint","quantity":2,"fields":{"color":"red","weight":1.5}}"""));
        var restId = IdOf(await restMade.Content.ReadAsStringAsync());
        var restRead = restId is null ? "" : await http.GetStringAsync($"{Items}/{restId}");
        var mcpRead = restId is null ? "" : Text(await Rpc(http, """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"items.get","arguments":{"id":""" + "\"" + restId + "\"}}}"));
        var mcpMade = Text(await Rpc(http, """{"jsonrpc":"2.0","id":10,"method":"tools/call","params":{"name":"items.create","arguments":{"name":"rope","quantity":1,"fields":{"color":"blue"}}}}"""));
        var restUnknown = await http.PostAsync(Items, Json("""{"name":"tape","quantity":1,"fields":{"size":"L"}}"""));
        var restUnknownBody = await restUnknown.Content.ReadAsStringAsync();
        var restWrong = await http.PostAsync(Items, Json("""{"name":"tape","quantity":1,"fields":{"weight":"heavy"}}"""));
        var restWrongBody = await restWrong.Content.ReadAsStringAsync();
        var mcpUnknown = await Rpc(http, """{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"items.create","arguments":{"name":"tape","quantity":1,"fields":{"size":"L"}}}}""");
        var mcpNested = await Rpc(http, """{"jsonrpc":"2.0","id":12,"method":"tools/call","params":{"name":"items.create","arguments":{"name":"tape","quantity":1,"fields":{"color":["red"]}}}}""");
        var restNested = await http.PostAsync(Items, Json("""{"name":"tape","quantity":1,"fields":{"color":["red"]}}"""));
        var restNestedBody = await restNested.Content.ReadAsStringAsync();
        var stored = await http.GetStringAsync(Items);
        ok &= Report(8, "field values round-trip, and undeclared or ill-typed values are refused on both surfaces",
            restMade.StatusCode == HttpStatusCode.OK && restRead.Contains("\"fields\":{\"color\":\"red\",\"weight\":1.5}")
            && mcpRead.Contains("paint x2") && mcpRead.Contains("color=red weight=1.5") && mcpMade.StartsWith("rope x1") && mcpMade.Contains("color=blue")
            && restUnknown.StatusCode == HttpStatusCode.BadRequest && restUnknownBody.Contains("fields.size is not a defined field")
            && restWrong.StatusCode == HttpStatusCode.BadRequest && restWrongBody.Contains("fields.weight must be number")
            && IsToolError(mcpUnknown) && Text(mcpUnknown).Contains("fields.size is not a defined field")
            && IsToolError(mcpNested) && Text(mcpNested).Contains("Non-scalar map value: 'fields.color'")
            && restNested.StatusCode == HttpStatusCode.BadRequest && restNestedBody.Contains("Non-scalar map value: 'fields.color'")
            && !stored.Contains("\"tape\""),
            $"REST POST with color=red, weight=1.5 -> {(int)restMade.StatusCode}, GET reads back fields {FieldsOf(restRead)}, "
            + $"MCP items.get reads \"{mcpRead}\"; MCP items.create answers \"{mcpMade}\"; "
            + $"undeclared size -> REST {(int)restUnknown.StatusCode} {restUnknownBody}, MCP {Kind(mcpUnknown)} \"{Text(mcpUnknown)}\"; "
            + $"weight \"heavy\" -> REST {(int)restWrong.StatusCode} {restWrongBody}; "
            + $"color [\"red\"] -> MCP {Kind(mcpNested)} \"{First(Text(mcpNested))}\", REST {(int)restNested.StatusCode} {First(restNestedBody)}; " + (stored.Contains("\"tape\"") ? "a refused item WAS stored" : "nothing refused was stored"));

        // Chapter 9. Any JSON value: items.inspect takes a JsonLiteValue, so the REST body and the MCP argument "value"
        // accept every shape and come back as they were sent, number text included. Both documents publish it with no
        // type: the empty schema in OpenAPI, no "type" member in the MCP input schema.
        var anyRest = await http.PostAsync($"{Items}/inspect", Json("""{"a":[1,2.50,"x"],"b":null}"""));
        var anyRestBody = await anyRest.Content.ReadAsStringAsync();
        var anyArray = Text(await Rpc(http, """{"jsonrpc":"2.0","id":13,"method":"tools/call","params":{"name":"items.inspect","arguments":{"value":[true,"y"]}}}"""));
        var anyNumber = Text(await Rpc(http, """{"jsonrpc":"2.0","id":14,"method":"tools/call","params":{"name":"items.inspect","arguments":{"value":7.0}}}"""));
        var inspect = tools.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .FirstOrDefault(t => t.GetProperty("name").GetString() == "items.inspect");
        var anyNode = inspect.ValueKind == JsonValueKind.Object ? Walk(inspect, "inputSchema", "properties", "value") : null;
        var bodyNode = Walk(openapi.RootElement, "paths", Items + "/inspect", "post", "requestBody", "content", "application/json", "schema");
        ok &= Report(9, "any JSON value over both surfaces",
            anyRest.StatusCode == HttpStatusCode.OK && anyRestBody == """{"kind":"Object","value":{"a":[1,2.50,"x"],"b":null}}"""
            && anyArray == """Array: [true,"y"]""" && anyNumber == "Number: 7.0"
            && anyNode is { } node && !node.TryGetProperty("type", out _) && anyNode.Value.GetRawText() == "{}"
            && bodyNode is { } schema && schema.GetRawText() == "{}",
            $"REST POST {Items}/inspect -> {(int)anyRest.StatusCode} {anyRestBody}; MCP items.inspect [true,\"y\"] -> \"{anyArray}\", 7.0 -> \"{anyNumber}\"; "
            + $"MCP value schema {(anyNode is { } n ? n.GetRawText() : "missing")}; OpenAPI request body schema {(bodyNode is { } b ? b.GetRawText() : "missing")}");

        return ok;
    }

    const string Fields = "/api/v1/fields";

    static JsonElement? Walk(JsonElement at, params string[] path)
    {
        foreach (var step in path)
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(step, out at)) return null;
        return at;
    }

    const string DemoMapProse = FieldProse.Mcp;

    static string Described(JsonElement? node) => node is { } n ? Walk(n, "description")?.GetString() ?? "" : "";

    static bool ScalarContainer(JsonElement? node) =>
        node is { } n && Walk(n, "type")?.GetString() == "object"
        && Walk(n, "additionalProperties", "type")?.GetRawText() == """["string","number","boolean","null"]""";

    static string Shape(JsonElement? node) =>
        node is { } n ? $"type {Walk(n, "type")?.GetRawText()}, values {Walk(n, "additionalProperties", "type")?.GetRawText()}" : "absent";

    static bool IsToolError(string rpc) => rpc.Contains("\"isError\":true");

    static string Kind(string rpc) => IsToolError(rpc) ? "tool error" : "result";

    static string Text(string rpc)
    {
        try
        {
            using var doc = JsonDocument.Parse(rpc);
            return Walk(doc.RootElement, "result") is { } result && result.TryGetProperty("content", out var content)
                ? string.Concat(content.EnumerateArray().Select(c => c.GetProperty("text").GetString()))
                : rpc;
        }
        catch (JsonException)
        {
            return rpc;
        }
    }

    static string FieldsOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return Walk(doc.RootElement, "fields")?.GetRawText() ?? "absent";
        }
        catch (JsonException)
        {
            return "unreadable";
        }
    }

    static string First(string text) => text.Split(". ")[0] + ".";

    static string? IdOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    static async Task<string> Rpc(HttpClient http, string body) =>
        await (await http.PostAsync("/mcp", Json(body))).Content.ReadAsStringAsync();

    static bool Report(int chapter, string title, bool passed, string detail)
    {
        Console.WriteLine($"{chapter}. {title}: {(passed ? "" : "FAILED ")}{detail}");
        return passed;
    }
}
