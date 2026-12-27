// What this demo shows
//   Controller classes declared once (ItemsController in Items.cs, FieldsController in Fields.cs), and three surfaces
//   the build generates from them: minimal-API endpoints (REST), an OpenAPI document, and MCP tools. Nothing is
//   discovered by reflection at run time: the generators write ordinary C# into the build, so the demo also publishes
//   with NativeAOT (PublishAot=true): the production image is that binary, static for musl (docs/demo-image.md).
//
// How to run it
//   dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1   (from the repository root)
//   dotnet run --project demo                 starts the server on http://127.0.0.1:5088 for curl or an MCP client
//   dotnet run --project demo -- --check      starts it on a free loopback port, calls it over HTTP, prints one line per
//                                             chapter and ends with "demo ok" (exit 0) or "demo FAILED" (exit 1)
//   ASPNETCORE_URLS=http://+:8080 ...         the address to listen on (the production image sets it)
//   dotnet run --project demo -- --health     asks the running server for /openapi.json and exits 0 on a 200, else 1
//
// The chapters --check prints (DemoCheck.cs)
//   1  REST: POST /api/v1/items creates an item, GET /api/v1/items/{id} reads it back, GET /api/v1/items lists it.
//   2  Outcomes: an action returns Outcome<T>; a refusal (Invalid, NotFound) becomes 400 or 404 with {"error": "..."}.
//   3  OpenAPI: GET /openapi.json is assembled by MapApiLite from the paths and schemas the generator wrote.
//   4  MCP: POST /mcp answers initialize, lists the tools declared with [McpTool], and calls one of them.
//   5  Authentication: an [Authorize] action answers 401 without a token and 200 with one (Auth.cs).
//   6  Fail closed: the same application without an IAuthenticator refuses to start, and says which service is missing.
//   7  Dynamic fields, declared: fields defined at run time (Fields.cs) sit in one [McpConfiguredMap] container, which
//      OpenAPI and the MCP argument schema publish as an object of scalars.
//   8  Dynamic fields, values: a value round-trips over REST and MCP; an undeclared or ill-typed one is refused on both.
//   9  Any JSON value round-trips over REST and MCP.
//  10  Two providers on each surface (DemoProviders in Auth.cs): the OpenAPI schemes, a personal access token and a
//      bearer token served, no credential refused, and [CurrentPat] null on REST, mapped on MCP.
//  11  A credential of one surface's list is refused on the other.
//  12  The modern MCP era: server/discover.
//  13  subscriptions/listen is told of a tool added at run time through IMcpToolRegistry.
//  14  events/poll reads an event of the demo's own type, published through IMcpEventSource.
//
// What the whole setup is
//   AddApiLite() registers the defaults the library ships (the open admission stage, the options below). MapApiLite()
//   maps every generated endpoint, serves the OpenAPI document and the MCP endpoint. The generators register each
//   assembly's endpoints, OpenAPI fragments and MCP host when the application starts, so nothing is listed by hand.
//   What the library does NOT default is who the caller is and what the caller may do: an application that declares
//   [Authorize] registers an IAuthenticator, and MapApiLite refuses to start without it (chapter 6).

using Neemle.ApiLite;
using ApiLiteDemo;

var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
if (args.Contains("--health"))
    return await HealthProbe.RunAsync(urls);

var check = args.Contains("--check");
var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseUrls(check ? "http://127.0.0.1:0" : string.IsNullOrWhiteSpace(urls) ? HealthProbe.DefaultUrl : urls);
builder.Logging.ClearProviders();

builder.Services.AddApiLite(o =>
{
    o.Title = "api.lite demo";
    o.Version = "0.1.0";
    o.McpServerName = "apilite-demo";
    o.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
    o.Mcp.Events = true;
});
builder.Services.AddSingleton<ItemStore>();
builder.Services.AddSingleton<FieldRegistry>();
builder.Services.AddSingleton<IAuthenticator, DemoAuthenticator>();

var app = builder.Build();
app.MapApiLite();
app.Services.GetRequiredService<IMcpEventTypeRegistry>().Add(new McpEventType(
    DemoCheck.ItemAdded, "an item was added", McpEventDelivery.Poll, """{"type":"object"}""",
    """{"type":"object","properties":{"name":{"type":"string"}}}""", new McpToolSecurity(McpToolAccess.Authenticated)));
app.MapGet(FieldsOpenApi.Path, (HttpContext ctx) =>
    Results.Text(FieldsOpenApi.Document(ctx.RequestServices.GetRequiredService<FieldRegistry>()), "application/json").ExecuteAsync(ctx));

if (!check)
{
    app.Run();
    return 0;
}

await app.StartAsync();
var ok = await DemoCheck.RunAsync(app.Urls.First(), app.Services);
await app.StopAsync();
Console.WriteLine(ok ? "demo ok" : "demo FAILED");
return ok ? 0 : 1;
