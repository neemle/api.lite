// What this demo shows
//   One controller class (ItemsController in Items.cs) declared once, and three surfaces the build generates from it:
//   minimal-API endpoints (REST), an OpenAPI document, and MCP tools. Nothing is discovered by reflection at run time:
//   the generators write ordinary C# into the build, so the demo also publishes with NativeAOT (PublishAot=true).
//
// How to run it
//   dotnet pack src/Neemle.Api.Lite/Neemle.Api.Lite.csproj -c Release -o artifacts -m:1   (from the repository root)
//   dotnet run --project demo                 starts the server on http://127.0.0.1:5088 for curl or an MCP client
//   dotnet run --project demo -- --check      starts it on a free loopback port, calls it over HTTP, prints one line per
//                                             chapter and ends with "demo ok" (exit 0) or "demo FAILED" (exit 1)
//
// The chapters --check prints
//   1  REST: POST /api/v1/items creates an item, GET /api/v1/items/{id} reads it back, GET /api/v1/items lists it.
//   2  Outcomes: an action returns Outcome<T>; a refusal (Invalid, NotFound) becomes 400 or 404 with {"error": "..."}.
//   3  OpenAPI: GET /openapi.json is assembled from the paths and schemas the generator wrote for this assembly.
//   4  MCP: POST /mcp answers initialize, lists the tools declared with [McpTool], and calls one of them.
//
// What this version still asks of you (Host.cs)
//   The generated code calls a few host types by name: the helper that turns an Outcome into an HTTP result, an
//   admission stage, and for MCP a [McpToolHost] class with the JSON-RPC dispatcher. Host.cs supplies them, and
//   ApiLiteDemo.csproj names the first two with the ApiLiteApiHelpers and ApiLiteAccountStage build properties. A later
//   version of the package ships defaults for all three, after which Host.cs and those properties go away.

using Neemle.Api.Lite.Generated;
using ApiLiteDemo;

var check = args.Contains("--check");
var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls(check ? "http://127.0.0.1:0" : "http://127.0.0.1:5088");
builder.Logging.ClearProviders();
builder.Services.AddSingleton<ItemStore>();
builder.Services.AddSingleton<IOpenStage, OpenStage>();

var app = builder.Build();

// The generated endpoint table of this assembly: one MapGet/MapPost/... per action of every [ApiController] class.
ApiLiteDemoEndpoints.MapApi(app);

// The generator writes the OpenAPI paths and schemas of this assembly as two JSON fragments; the host chooses the title,
// the version and the URL of the document.
app.MapGet("/openapi.json", () => Results.Text(
    "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"api.lite demo\",\"version\":\"0.1.0\"},"
    + "\"paths\":{" + ApiLiteDemoOpenApi.Paths + "},\"components\":{\"schemas\":{" + ApiLiteDemoOpenApi.Schemas + "}}}",
    "application/json"));

if (!check)
{
    app.Run();
    return 0;
}

await app.StartAsync();
var ok = await DemoCheck.RunAsync(app.Urls.First());
await app.StopAsync();
Console.WriteLine(ok ? "demo ok" : "demo FAILED");
return ok ? 0 : 1;
