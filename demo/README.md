# The api.lite demo

A small inventory service: items with a name and a quantity, kept in memory. It is the library's own proof that the
packed package works on its own: the demo references the package `Neemle.ApiLite` from `artifacts/` and nothing else
of this repository.

## Run it

From the repository root:

```
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
dotnet run --project demo
```

The server listens on `http://127.0.0.1:5088`. Try it:

```
curl -s -X POST http://127.0.0.1:5088/api/v1/items -H 'content-type: application/json' -d '{"name":"bolts","quantity":3}'
curl -s http://127.0.0.1:5088/api/v1/items
curl -s http://127.0.0.1:5088/openapi.json
curl -s -X DELETE http://127.0.0.1:5088/api/v1/items/<id> -H 'authorization: Bearer demo-token'
curl -s -X POST http://127.0.0.1:5088/mcp -H 'content-type: application/json' -H 'authorization: Bearer demo-token' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"items.list","arguments":{}}}'
```

`dotnet run --project demo -- --check` starts the same server on a free loopback port, calls it, prints one line per
chapter and ends with `demo ok` (exit code 0) or `demo FAILED` (exit code 1). CI runs it that way.

## How to read it

| File | What it shows |
| --- | --- |
| `Items.cs` | the whole API: the item records, the JSON context NativeAOT needs, `ItemsController` and the one-line MCP host. Each action is declared once with `[Get]`/`[Post]`/`[Put]`/`[Delete]`; three of them are also MCP tools (`[McpTool]`). |
| `Program.cs` | the host: `AddApiLite()`, the two services the demo itself owns (the store and the authenticator), `MapApiLite()`, run. |
| `Auth.cs` | who the caller is: an `IAuthenticator` that accepts one fixed bearer token. The library ships none on purpose. |
| `DemoCheck.cs` | the `--check` mode: the demo calling itself over HTTP. |
| `ApiLiteDemo.csproj` | one `PackageReference` and `PublishAot=true`; no `ApiLite*` build property. |

## The chapters `--check` prints

| # | Chapter | What it proves |
| --- | --- | --- |
| 1 | REST | `POST /api/v1/items`, `GET /api/v1/items/{id}` and `GET /api/v1/items` are generated from the controller's actions. |
| 2 | Outcomes | an action returns `Outcome<T>`; `Invalid` becomes `400` and `NotFound` becomes `404`, with `{"error": "..."}`. |
| 3 | OpenAPI | `GET /openapi.json`, served by `MapApiLite()`, carries the routes and the `[ApiParam]` descriptions the generator published. |
| 4 | MCP | `POST /mcp` refuses a call without the token, answers `initialize`, lists the `[McpTool]` actions and calls `items.list`. |
| 5 | Authentication | the `[Authorize]` `DELETE` answers `401` without the token and `200` with it. |
| 6 | Fail closed | the same application built without an `IAuthenticator` does not start: `MapApiLite()` names the missing service and the action that needs it. |

## NativeAOT

`PublishAot=true` is set in the project. The generated code uses no reflection: request bodies and responses go through
the `DemoJson` source-generated JSON context, which is why every type the API reads or writes is listed there. A body
type missing from a JSON context is reported by the generator at build time (`APILITE001`).
