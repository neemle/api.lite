# Build properties

Set these in the project file (or a `Directory.Build.props`) of a project that references `Neemle.ApiLite`. The
package makes each binding visible to the generator (`buildTransitive/Neemle.ApiLite.props`); an empty value means the
default.

## Bindings: the types the generated code names

| Property | Default | Set it when |
| --- | --- | --- |
| `ApiLiteApiHelpers` | `Neemle.ApiLite.ApiHelpers` | you answer refusals with your own body: name your static class with `Unauthorized()`, `Forbidden()` and `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteTenantAccess` | `Neemle.ApiLite.ITenantAccess` | you keep your own access service instead of implementing `ITenantAccess` (see [concepts](concepts.md#the-host-contract)) |
| `ApiLiteAccountStage` | `Neemle.ApiLite.IAccountStage` | you keep your own admission stage; `AddApiLite()` registers `OpenAccountStage` for the default |
| `ApiLiteRequestFacts` | `Neemle.ApiLite.RequestFacts` | you keep your own per-request facts with `Of(HttpContext)`, `TenantId` and `ProjectId` |
| `ApiLiteProjectOfKinds` | `Neemle.ApiLite.ProjectOfKinds` | an MCP tool declares a `Resolved` account scope |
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

The defaults name types the runtime ships, so a project with no `ApiLite*` property compiles. `ITenantAccess` is an
interface with no implementation in the library: an application with `{workspaceId}` or `{projectId}` routes registers
one, and `MapApiLite()` refuses to start without it.

## Switches

| Property | Effect |
| --- | --- |
| `ApiLiteRuntimeOnly` | `true`: the generator does not run in this project; it gets the runtime types only |
| `ApiLitePreCompile` | `true`: run the generators before the compiler (see [pre-compile mode](precompile.md)) |
| `ApiLitePreCompileOutputPath` | where the pre-compile runner writes its files (default `obj/<cfg>/<tfm>/generated/Neemle.ApiLite.Generator/`) |
| `ApiLitePreCompileBefore` | the targets the pre-compile target runs before (default `NeemleRewrite;CoreCompile`) |

The generator runs only in a project that references the package directly. A project that gets the package through
another project receives the runtime types and no generated code.
