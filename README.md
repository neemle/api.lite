# Neemle.ApiLite

Neemle.ApiLite is a set of C# source generators for ASP.NET Core. You write a controller class once; the build turns
it into three things:

- **minimal-API endpoints**: one `MapGet`/`MapPost`/... per action, with parameter binding, declared constraints,
  authentication and permission checks written out as plain code;
- **an OpenAPI document**: the paths and schemas of every action, as JSON fragments the host serves;
- **MCP tools**: the actions marked `[McpTool]` become tools of a Model Context Protocol server, with an argument schema,
  argument validation and a typed dispatcher.

Everything is decided at build time. Nothing is discovered by reflection when the application runs, so an application
that uses the package can be published with NativeAOT: the demo is, as a fully static musl executable, and the curl
suite runs against it ([the demo image](docs/demo-image.md)).

**Status:** pre-release (0.x). Names, generated shapes and build properties may change between versions. The package
is built from source into a local NuGet feed (`artifacts/`); it is not published yet.

## A first look

```csharp
using Neemle.ApiLite;

[ApiController("items")]
public class ItemsController(ItemStore store)
{
    [McpTool("items.get", Description = "Read one item by id.", Mask = "Item not found",
        View = typeof(ItemView), Malformed = ["id = id must be a valid UUID"])]
    [Get("{id}")]
    public Task<Outcome<Item>> Get([ApiParam("item id")] Guid id) =>
        Task.FromResult(store.Find(id) is { } item ? Outcome<Item>.Ok(item) : Outcome<Item>.NotFound("Item not found"));
}
```

`Item`, `ItemStore` and `ItemView` are the application's own types (the demo's are in `demo/Items.cs`). From this one
declaration the build writes a `GET /api/v1/items/{id}` endpoint, its OpenAPI path with the parameter
description, and an MCP tool `items.get` whose `id` argument is validated before the action runs. An `Outcome<T>`
becomes `200` with the value, or `404` with `{"error": "Item not found"}`, on HTTP and as an MCP tool error.

**Routes.** The global prefix `/api/v1` is opt-in per controller: it applies only to a controller with a non-empty
prefix (`[ApiController("items")]`) or with `Versioned = true`. The route of such an action is the global prefix, the
controller prefix and the action's route, joined. A controller with an empty prefix and no `Versioned = true` is
served at the route its actions state, with no global prefix. An assembly attribute
`[assembly: ApiRoutePrefix("/internal/v2")]` replaces `/api/v1` for every opted-in controller of that assembly.

## Serving it

```csharp
using Neemle.ApiLite;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddApiLite();             // the defaults the library ships
builder.Services.AddSingleton<ItemStore>();
var app = builder.Build();
app.MapApiLite();                          // every generated endpoint, GET /openapi.json and POST /mcp
app.Run();
```

The generators register each assembly's endpoints, OpenAPI fragments and MCP host from a module initializer, so
`MapApiLite()` finds them without reflection and without a list kept by hand. MCP needs one more line, the class the
generator completes with the tool catalogue and dispatcher:

```csharp
using Neemle.ApiLite;

[McpToolHost]
public partial class Mcp : McpHost;
```

**Fail closed.** The library ships defaults only for what cannot let anyone in: the `{"error": "..."}` result helper and
an admission stage that adds no check of its own (`OpenAdmissionStage`). It ships no `IAuthorizer` and no
`IAuthenticator` of its own (`AddApiLite()` registers only an internal facade over the providers configured with
`options.Auth`, which counts as none at start-up), and it knows no model of your application: whether it has
organisations, projects or none is yours to declare, with assembly attributes the generators read at build time
([concepts](docs/concepts.md#routes-models-and-gates)). An application whose actions need one of these services
registers it, and `MapApiLite()` refuses to start without it, naming the missing service and the actions that need it.
The same check covers every controller constructor dependency. An application with no declared model, like the demo,
needs no access declaration, and the demo writes none.

**Your own MCP endpoint.** An application that needs its own `POST /mcp` (its own authentication, its own policy
checks before a tool runs) declares a plain `[McpToolHost] partial class` and serves it with the same pieces
`McpHost` uses: `McpJsonRpc.ServeAsync` (parse errors, notifications, ids), `McpJsonRpc.Route` (`initialize`, `ping`,
`tools/list`, `tools/call`), `McpToolsListJson.Render`, and `McpToolIndex` for the argument checks before dispatch.
`McpMarkupLeakGate` is an optional check that refuses free-text arguments carrying captured tool-call markup. See
[Concepts](docs/concepts.md#serving-mcp-from-your-own-endpoint).

The [demo](demo/README.md) is a complete, runnable service built this way. It also runs as a container:
`docker compose up --build` ([the demo as a container](docs/demo-image.md)).

## Documentation

- [Concepts](docs/concepts.md): what the generators read and write, the models, gates and audits an application
  declares, and the host contract the generated code calls.
- [Migrating to model declarations](docs/migration-model-declaration.md): the change from the former access surface,
  step by step, and what has no effect after it.
- [Build properties](docs/build-properties.md): every `ApiLite*` property, its default and when to set it.
- [Pre-compile mode](docs/precompile.md): running the generators before the compiler with the packaged runner.
- [Diagnostics](docs/diagnostics.md): every `APILITE###` diagnostic the generators report.
- [Dynamic fields](docs/dynamic-fields.md): fields defined while the application runs, carried in one `[McpConfiguredMap]` container.
- [JSON](docs/json.md): request bodies, `Outcome<T>` values and MCP envelopes through generated json.lite codecs.
- [Peer generators](docs/peer-generators.md): what a generator that adds members to a body type must do for the ApiLite
  generators to see them, and the APILITE031 warning when it does not.
- [Testing](docs/testing.md): the test stages, run in Docker with `docker/test/run.sh`.
- [Development manual](docs/development-manual.md): the host's needs, build and test, the repository layout, the three
  test projects, proving a change with a mutant, and how the package is put together.
- [Installation manual](docs/installation-manual.md): the package and its dependencies, the feeds and the `nuget-local`
  feed, referencing the package, the in-compiler and pre-compile modes, and checking the result.
- [Configuration manual](docs/configuration-manual.md): every build property, attribute member, runtime option and
  diagnostic setting with its default, the MCP and OpenAPI surface, the two JSON paths, and the versioning scheme.

## What is in the repository

| Path | What it is |
| --- | --- |
| `src/Neemle.ApiLite.Generator` | the generators: endpoints, OpenAPI, MCP tools, the legacy request-body validation and the start-up registration; they write C# through `Neemle.CSharpComposer` |
| `src/Neemle.ApiLite.Runtime` | the attributes and the small runtime the generated code calls (`Outcome<T>`, MCP wire helpers, argument binders) |
| `src/Neemle.ApiLite.Runner` | an optional runner that executes the generators before the compiler (pre-compile mode) |
| `src/Neemle.ApiLite` | the package project: it packs the three assemblies above into one `Neemle.ApiLite` package |
| `tests/Neemle.ApiLite.UnitTests` | the library's unit tests: small sources compiled in memory against the generators |
| `tests/Neemle.ApiLite.IntegrationTests` | tests that run the generated code through ASP.NET and MCP |
| `tests/Neemle.ApiLite.TestSupport` | the harness the two share (it holds no test) |
| `tests/PackConsumer` | the throwaway consumer `scripts/PackCheck` builds against the packed package |
| `demo` | an inventory service that uses only the packed package |
| `scripts` | `PackCheck`, `CoverageGate` (projects), `NupkgTool.cs`, `CoverageGaps.cs`, run with `dotnet run` |
| `docker/test` | `run.sh`, which runs every check in Docker, and its image ([Testing](docs/testing.md)) |

## The package

One package, `Neemle.ApiLite`:

- `analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll`: the generators;
- `lib/net10.0/Neemle.ApiLite.Runtime.dll`: the runtime;
- `buildTransitive/`: the build properties the generators read and the targets described below;
- `tools/runner/`: the pre-compile runner (its own assembly and runtimeconfig, nothing else).

It declares three NuGet dependencies and carries no copy of any of them. Two are used at build time only, with compile
assets only, and nothing of them is copied into an application's output:

- `Neemle.CSharpComposer`: the generators write C# through it. A build target of the package hands the restored
  assembly to the compiler next to the generator.
- `Microsoft.CodeAnalysis.CSharp`: the pre-compile runner loads the compiler from the restored package.

The third, `Neemle.JsonLite`, flows to an application with all its assets: its runtime (`JsonCodec<T>`), its analyzers
(the emitter the generator binds to) and its build files.

The generators run only in a project that references the package directly. A project that gets the package through
another project receives the runtime types and no generated code; `ApiLiteRuntimeOnly=true` does the same for a direct
reference.

## Build properties

The generated code calls a few types by name, and a few switches change how the generators run. Each is an `ApiLite*`
build property with a default, set in the project file of the host. [Build properties](docs/build-properties.md) is
the one full table: every property, its default and when to set it, among them `ApiLiteRuntimeOnly` (no generator in
this project, runtime types only) and `ApiLitePreCompile` (run the generators with the packaged runner before the
compiler instead of inside it).

Every default names a type the runtime ships, except `ApiLiteResolvableKinds` (a class of yours that a tool with a
`Resolved` access needs), and the two data-access hooks default to `none`, so a project with no `ApiLite*` property
compiles unless a tool declares a `Resolved` access. A host with its own types (an existing helper, its own result type)
points the generated code at them instead.

## Building and checking

On your machine every check runs in Docker; the host needs Docker with Compose and no .NET SDK. CI also runs the strict
build and the pack once outside Docker (the job `quick build and pack`, below).

```
docker/test/run.sh implemented
```

This runs stage `unit` (the runner's own shell tests in `tests/shell`, the strict build and every test) and then stage
`integration` and stage `curl-dev` (the demo built and started in the container and driven route by route with curl),
stopping at the first failure. Inside the containers the stages run these commands, in this order:

```
dotnet build Neemle.ApiLite.slnx -c Release -warnaserror
dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release --no-build
dotnet test tests/Neemle.ApiLite.IntegrationTests/Neemle.ApiLite.IntegrationTests.csproj -c Release --no-build
dotnet src/Neemle.ApiLite.Runner/bin/Release/net10.0/Neemle.ApiLite.Runner.dll --self-test
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
dotnet run --project scripts/PackCheck -- package artifacts
dotnet run --project scripts/PackCheck -- demo-guard-self-test
dotnet run --project scripts/PackCheck -- demo-guard
dotnet run --project demo -c Release -- --check
bash docker/test/curl/self-test.sh
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
dotnet build demo -c Release
bash docker/test/curl/run-suite.sh <results folder>
```

[Testing](docs/testing.md) lists the stages, the exit statuses, where results go (`.dev-temp/test-results/<stage>/`)
and the stages that do not apply; the [development manual](docs/development-manual.md) covers the whole working loop.

`dotnet pack` first runs the target `ApiLiteCleanPackageOutput`, which deletes this package's earlier
`Neemle.ApiLite.<version>` packages (those whose nuspec names the id `Neemle.ApiLite`) from the top of the output
folder, so it holds exactly one.
`PackCheck package` checks the package entries and its declared dependencies, then builds throwaway consumers
against the packed file: a default reference, a runtime-only reference, an analyzer-only reference (must fail), the
pre-compile mode (its output must equal the in-compiler output), a project downstream of a consumer, and a second
library adding the same Composer path. It also runs the packed runner's self-test against the declared compiler and
against the SDK's own compiler, and checks that a runner with no compiler to load stops with a named error.
`PackCheck demo-guard` checks that the demo consumes the packed package and no project of this repository, and
`demo-guard-self-test` plants each way around that check and requires the guard to refuse it.

`.github/workflows/ci.yml` runs the stages one job each through `docker/test/run.sh` (`unit`, `integration`, `curl-dev`,
`curl-prod`, then `prod`, in that order, and the security stages `sast`, `leak` and `dast`), with no .NET SDK step and no
`dotnet` command on the runner; the commands above are what the first two stages run inside the container. A separate job,
`quick build and pack`, runs the strict build and the pack without Docker on the shared self-hosted runners (on
`ubuntu-latest` for a pull request from a fork).

## License

[MIT](LICENSE). Copyright (c) 2026 Neemle.
