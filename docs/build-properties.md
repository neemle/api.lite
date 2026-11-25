# Build properties

Set these in the project file (or a `Directory.Build.props`) of a project that references `Neemle.Api.Lite`. The
package makes each binding visible to the generator (`buildTransitive/Neemle.Api.Lite.props`); an empty value means the
default.

## Bindings: the types the generated code names

| Property | Default | Set it when |
| --- | --- | --- |
| `ApiLiteApiHelpers` | `Neemle.Api.Lite.ApiHelpers` | always in this version: name your static class with `Unauthorized()`, `Forbidden()` and `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteTenantAccess` | `Neemle.Api.Lite.ITenantAccess` | a route has a `{workspaceId}` or `{projectId}` token: name your tenant access type (see [concepts](concepts.md#the-host-contract)) |
| `ApiLiteAccountStage` | `Neemle.Api.Lite.IAccountStage` | always in this version: name the service with `AdmitAsync(HttpContext)` that every action awaits |
| `ApiLiteRequestFacts` | `Neemle.Api.Lite.RequestFacts` | a route has a `{workspaceId}` or `{projectId}` token, or an action requires a permission |
| `ApiLiteProjectOfKinds` | `Neemle.Api.Lite.ProjectOfKinds` | an MCP tool declares a `Resolved` account scope |
| `ApiLiteOutcome` | `Neemle.Api.Lite.Outcome<T>` | you return your own result type instead of the runtime's |
| `ApiLiteOutcomeErrorKind` | `Neemle.Api.Lite.OutcomeErrorKind` | together with `ApiLiteOutcome` |
| `ApiLiteClearable` | `Neemle.Api.Lite.Clearable<T>` | rarely: the three-state argument type of MCP tools |
| `ApiLiteStrictNumeric` | `Neemle.Api.Lite.StrictNumeric<T>` | rarely: the strict numeric argument type of MCP tools |
| `ApiLiteMcpWire` | `Neemle.Api.Lite.McpWire` | rarely: the MCP JSON-RPC writers |
| `ApiLiteMcpArgs` | `Neemle.Api.Lite.McpArgs` | rarely: the MCP argument binders |
| `ApiLiteMcpArgumentValidation` | `Neemle.Api.Lite.McpArgumentValidation` | rarely: the MCP argument checks |
| `ApiLiteMcpToolSpec` | `Neemle.Api.Lite.McpToolSpec` | rarely: the MCP catalogue entry type |
| `ApiLiteMcpToolArgumentSpec` | `Neemle.Api.Lite.McpToolArgumentSpec` | rarely: the MCP catalogue argument type |
| `ApiLiteActorEnter` | an ORM hook that opens a per-user actor scope | `none` when you use no such hook (the demo does) |
| `ApiLiteUniqueViolationCatch` | a `catch` clause for a PostgreSQL unique violation, answered `409` with `{"error":"a record with these values already exists"}` | `none` when you use no database, or your own `catch (...) when (...)` clause |

In this version the defaults of `ApiLiteApiHelpers`, `ApiLiteTenantAccess`, `ApiLiteAccountStage`,
`ApiLiteRequestFacts` and `ApiLiteProjectOfKinds` name types the runtime does not ship yet, so a project that uses them
sets the property. The last two defaults are expected to become `none`.

## Switches

| Property | Effect |
| --- | --- |
| `ApiLiteRuntimeOnly` | `true`: the generator does not run in this project; it gets the runtime types only |
| `ApiLitePreCompile` | `true`: run the generators before the compiler (see [pre-compile mode](precompile.md)) |
| `ApiLitePreCompileOutputPath` | where the pre-compile runner writes its files (default `obj/<cfg>/<tfm>/generated/Neemle.Api.Lite.Generator/`) |
| `ApiLitePreCompileBefore` | the targets the pre-compile target runs before (default `NeemleRewrite;CoreCompile`) |

The generator runs only in a project that references the package directly. A project that gets the package through
another project receives the runtime types and no generated code.
