# The api.lite demo

A small inventory service: items with a name, a quantity and any fields defined while it runs, kept in memory. It is the library's own proof that the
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
curl -s -X POST http://127.0.0.1:5088/api/v1/fields -H 'content-type: application/json' -d '{"key":"color","kind":"text"}'
curl -s -X POST http://127.0.0.1:5088/api/v1/items -H 'content-type: application/json' -d '{"name":"paint","quantity":2,"fields":{"color":"red"}}'
curl -s http://127.0.0.1:5088/api/v1/items
curl -s http://127.0.0.1:5088/openapi.json
curl -s -X DELETE http://127.0.0.1:5088/api/v1/items/<id> -H 'authorization: Bearer demo-token'
curl -s -X POST http://127.0.0.1:5088/mcp -H 'content-type: application/json' -H 'authorization: Bearer demo-token' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"items.list","arguments":{}}}'
```

The demo also builds as a container image and runs with `docker compose up --build` from the repository root; its health
probe is `ApiLiteDemo --health` (`Health.cs`), which asks the running server for `/openapi.json` and exits 0 on a 200.
The address comes from `ASPNETCORE_URLS`, default `http://127.0.0.1:5088`. See `docs/demo-image.md` in the repository.

`dotnet run --project demo -- --check` starts the same server on a free loopback port, calls it, prints one line per
chapter and ends with `demo ok` (exit code 0) or `demo FAILED` (exit code 1). CI runs it that way.

## How to read it

| File | What it shows |
| --- | --- |
| `Items.cs` | the whole API: the item records, `ItemsController` and the one-line MCP host. Each action is declared once with `[Get]`/`[Post]`/`[Put]`/`[Delete]`; three of them are also MCP tools (`[McpTool]`). |
| `Program.cs` | the host: `AddApiLite()`, the three services the demo itself owns (the store, the field registry and the authenticator), `MapApiLite()`, run. |
| `Auth.cs` | who the caller is: an `IAuthenticator` that accepts one fixed bearer token (the library ships none on purpose), and `DemoProviders`, a provider list per surface with a personal access token and an ASP.NET-delegation provider. |
| `Caller.cs` | `CallerController`, whose one action takes `[CurrentPat]` on both surfaces. |
| `Fields.cs` | fields defined at run time: the in-memory field registry, the check that holds an item's values against it, and the `fields` controller. |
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
| 7 | Dynamic fields: declared | two fields are defined at run time (`POST /api/v1/fields`); `/openapi.json` and the `items.create` argument schema in `tools/list` publish `NewItem.fields` as the generator declares it, one container whose values are scalars and whose keys are not listed; the generated `ConfiguredMap` pointer names where an application would splice keys in; the `fields.list` tool lists them. See [dynamic fields](../docs/dynamic-fields.md). |
| 8 | Dynamic fields: values | a value written over REST reads back over REST and MCP, a value written over MCP comes back from it; an undeclared field and a value of the wrong type are refused with `400` on REST and a tool error on MCP (the application's check), and a non-scalar value is refused by the generated MCP argument check before the action runs. |
| 9 | Any JSON value | `items.inspect` takes any JSON over REST and MCP and answers it as it was sent. |
| 10 | Two providers per surface | on a second host (`DemoProviders` in `Auth.cs`): `/openapi.json` declares every scheme it references; REST serves a personal access token or the demo's bearer token, MCP a personal access token or a delegated bearer token; no credential is `401`; `[CurrentPat]` is `null` on REST and on MCP holds what the demo's `IPatMapper` made of the token. |
| 11 | Independent surfaces | the REST-only bearer token is refused on MCP, and the MCP-only delegated token on REST. See [authentication](../docs/authentication.md). |
| 12 | MCP discovery | a request of revision `2026-07-28` calls `server/discover`, which declares the revision, `listChanged` for tools and the events extension. |
| 13 | Runtime tools | a `subscriptions/listen` stream receives `notifications/tools/list_changed` when the demo adds a tool through `IMcpToolRegistry`, and the tool is called. |
| 14 | Events | `events/poll` reads an event the demo publishes through `IMcpEventSource`, of the type `Program.cs` declares. See [MCP events](../docs/mcp-events.md). |

## NativeAOT

`PublishAot=true` is set in the project. The generated code uses no reflection: request bodies and responses go through
the JSON codecs the generator writes at build time for every body and every `Outcome<T>` value (see
[JSON](../docs/json.md)), so the demo has no JSON code and lists no type by hand.

The production image publishes the demo as a fully static NativeAOT executable for musl (`-r linux-musl-x64`, no
separate library, `FROM scratch`), and the same curl suite that runs against the JIT build runs against that image
(stages 6 and 7 of `docker/test/run.sh`); see `docs/demo-image.md` in the repository.
