# Build properties

Set these in the project file (or a `Directory.Build.props`) of a project that references `Neemle.ApiLite`. The
package makes each binding visible to the generator (`buildTransitive/Neemle.ApiLite.props`); an empty value means the
default.

## Bindings: the types the generated code names

| Property | Default | Set it when |
| --- | --- | --- |
| `ApiLiteApiHelpers` | `Neemle.ApiLite.ApiHelpers` | you answer refusals with your own body: name your static class with `Unauthorized()`, `Forbidden()` and `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteTenantAccess` | `Neemle.ApiLite.ITenantAccess` | you keep your own access service instead of implementing `ITenantAccess` (see [concepts](concepts.md#the-host-contract)) |
| `ApiLiteAdmissionStage` | `Neemle.ApiLite.IAdmissionStage` | you keep your own admission stage; `AddApiLite()` registers `OpenAdmissionStage` for the default |
| `ApiLiteRequestFacts` | `Neemle.ApiLite.RequestFacts` | you keep your own per-request facts with `Of(HttpContext)`, `TenantId` and `ScopeId` |
| `ApiLiteResolvableKinds` | `Neemle.ApiLite.ResolvableKinds` | an MCP tool declares `[McpTenancy(Resolved, Kind = ...)]`: a static class whose string constants are the kinds the host can resolve to a scope |
| `ApiLiteOutcome` | `Neemle.ApiLite.Outcome<T>` | you return your own result type instead of the runtime's |
| `ApiLiteOutcomeErrorKind` | `Neemle.ApiLite.OutcomeErrorKind` | together with `ApiLiteOutcome` |
| `ApiLiteClearable` | `Neemle.ApiLite.Clearable<T>` | rarely: the three-state argument type of MCP tools |
| `ApiLiteStrictNumeric` | `Neemle.ApiLite.StrictNumeric<T>` | rarely: the strict numeric argument type of MCP tools |
| `ApiLiteMcpWire` | `Neemle.ApiLite.McpWire` | rarely: the MCP JSON-RPC writers |
| `ApiLiteMcpArgs` | `Neemle.ApiLite.McpArgs` | rarely: the MCP argument binders |
| `ApiLiteMcpArgumentValidation` | `Neemle.ApiLite.McpArgumentValidation` | rarely: the MCP argument checks |
| `ApiLiteMcpToolSpec` | `Neemle.ApiLite.McpToolSpec` | rarely: the MCP catalogue entry type |
| `ApiLiteMcpToolArgumentSpec` | `Neemle.ApiLite.McpToolArgumentSpec` | rarely: the MCP catalogue argument type |
| `ApiLiteActorEnter` | `none` | your data layer opens a per-user scope: the expression called with the user id, for example `global::My.Db.EnterUser` |
| `ApiLiteUniqueViolationCatch` | `none` | your database reports duplicates as an exception: a `catch (...) when (...)` clause, answered `409` with `{"error":"a record with these values already exists"}` |

## JSON

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLiteJson` | `jsonlite` | `jsonlite`: request bodies, `Outcome<T>` values and `[McpEnvelope]` results go through the codecs the generator emits with the embedded json.lite emitter (see [JSON](json.md)). `stj`: the System.Text.Json context path of 0.1.0-pre.5, kept for one release so a consumer can compare both outputs; it will be removed. |
| `JsonLiteRootAttributes` | empty | more codec roots: metadata names of attributes whose carriers (a type, or the declared type of a property, field or parameter) get a codec too |
| `JsonLiteNaming`, `JsonLiteEnumStyle`, `JsonLiteNameAttributes`, `JsonLiteIgnoreAttributes`, `JsonLiteStringEnumAttributes` | json.lite's defaults | passed to the emitter as json.lite documents them |

`JsonLiteRootAttributes` and `JsonLiteIgnoreAttributes` also decide which types and members the manifest of seen
members lists, so what the `APILITE031` warning compares: see [peer generators](peer-generators.md).

## Route tokens

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLiteTenantRouteToken` | `tenantId` | the route token whose value is the tenant id: a route carrying it runs the generated tenant check. `none` turns the tenant check off. |
| `ApiLiteScopeRouteToken` | `scopeId` | the route token whose value is the id of a scope inside a tenant: a route carrying it runs the generated scope check. `none` turns it off. |

A `StampFrom` value carries the tenant and scope ids as properties named after the two tokens with the first letter
upper-cased (`TenantId` and `ScopeId` by default).

The first sentence a `[McpConfiguredMap]` container publishes is not a build property, because an analyzer-config value
is cut at `#` or `;`. State it in assembly metadata, in the assembly that declares the container or in one it references:
`[assembly: AssemblyMetadata("Neemle.ApiLite.McpMapProse", "...")]` for the MCP schemas and
`[assembly: AssemblyMetadata("Neemle.ApiLite.OpenApiMapProse", "...")]` for the OpenAPI document. Without one, the
library's neutral sentence is published.

The defaults name types the runtime ships, so a project with no `ApiLite*` property compiles. `ITenantAccess` is an
interface with no implementation in the library: an application with tenant or scope routes registers
one, and `MapApiLite()` refuses to start without it.

## Switches

| Property | Effect |
| --- | --- |
| `ApiLiteRuntimeOnly` | `true`: the generator does not run in this project; it gets the runtime types only |
| `GenerateMSBuildEditorConfigFile` | the SDK's own property; leave it as it is or `true`: the package hands its options to the compiler through the `.editorconfig` the SDK generates, and any other value fails the build with `PRECOMPILE008` in a project where the generators run (see [pre-compile mode](precompile.md)) |
| `ApiLitePreCompile` | `true`: run the generators before the compiler (see [pre-compile mode](precompile.md)) |
| `ApiLitePreCompileOutputPath` | where the pre-compile runner writes its files (default `obj/<cfg>/<tfm>/generated/Neemle.ApiLite.Generator/`) |
| `ApiLitePreCompileBefore` | the targets the pre-compile target runs before (default `NeemleRewrite;CoreCompile`) |

**`ApiLitePreCompile`.** The property is compiler-visible (`assets/Neemle.ApiLite.props`), so the generators that
run inside the compiler read it too: when it is `true` every one of them stands down, reading nothing, writing no
file and reporting no diagnostic (`ApiLiteBindings.PreCompile`). The `ApiLitePreCompile` target reads it as well, and
both read it the same way: `true`, in any case and with spaces around it, is the only value that turns the mode on
(`yes` and `on` do not). It is read from MSBuild only: a copy of the key in a `.globalconfig` or `.editorconfig`, with `=` or `:` as the
separator, is refused at build time with `PRECOMPILE007` (the files present when the check runs, see
[pre-compile mode](precompile.md)). It needs the generated `.editorconfig`: with `GenerateMSBuildEditorConfigFile`
set to a value other than `true` it fails the build with `PRECOMPILE008` (the package checks that in every mode, see
[pre-compile mode](precompile.md)). When it is `true` the target runs the
packaged runner and adds the files the runner wrote to the compilation. The package's generator assembly stays among
the project's analyzers, so its analyzer still runs; the generators in it run once, in the runner, and not again
inside the compiler (`assets/Neemle.ApiLite.targets`). The runner is given every `ApiLite*` and `JsonLite*` build
property of the project that the compiler's run would read, so `JsonLiteRootAttributes`, `JsonLiteIgnoreAttributes`
and the other emitter properties reach it. It is never given `ApiLitePreCompile` itself
(`GlobalOptionsProvider.Forwards`).

**`NeemleRewrite`.** The default of `ApiLitePreCompileBefore` names `NeemleRewrite` ahead of `CoreCompile`. It is a
target of another package. MSBuild ignores a name in `BeforeTargets` that no target defines, so the default is harmless
in a project that has no such target. To order the pre-compile target before other targets, set the property to their
names; an empty value means the default.

A generator of another package that adds members to a body type has its own contract with these generators, and its
own routes; [peer generators](peer-generators.md) states it.

The generator runs only in a project that references the package directly. A project that gets the package through
another project receives the runtime types and no generated code.
