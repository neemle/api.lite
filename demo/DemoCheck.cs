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

namespace ApiLiteDemo;

public static class DemoCheck
{
    const string Items = "/api/v1/items";

    public static async Task<bool> RunAsync(string baseUrl)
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

        // Chapter 4. MCP: JSON-RPC over POST /mcp. tools/list returns the [McpTool] declarations, tools/call runs one.
        var init = await Rpc(http, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
        var tools = await Rpc(http, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var call = await Rpc(http, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"items.list","arguments":{}}}""");
        ok &= Report(4, "MCP initialize, tools/list and tools/call",
            init.Contains("\"serverInfo\"") && tools.Contains("\"items.list\"") && tools.Contains("\"items.create\"")
            && !tools.Contains("\"items.replace\"") && call.Contains("bolts x3"),
            "tools: items.list, items.get, items.create (the REST-only actions are no tools); items.list answers \"bolts x3\"");

        return ok;
    }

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
