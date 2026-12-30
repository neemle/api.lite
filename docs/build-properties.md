# Build properties

Set these in the project file (or a `Directory.Build.props`) of a project that references `Neemle.ApiLite`. The
package makes each binding visible to the generator (`buildTransitive/Neemle.ApiLite.props`); an empty value means the
default.

## Bindings: the types the generated code names

| Property | Default | Set it when |
| --- | --- | --- |
| `ApiLiteApiHelpers` | `Neemle.ApiLite.ApiHelpers` | you answer refusals with your own body: name your static class with `Unauthorized()`, `Forbidden()` and `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteAdmissionStage` | `Neemle.ApiLite.IAdmissionStage` | you keep your own admission stage; `AddApiLite()` registers `OpenAdmissionStage` for the default |
| `ApiLiteResolvableKinds` | `Neemle.ApiLite.ResolvableKinds` | an MCP tool declares `[McpAccess(McpAccessClass.Resolved, Kind = ...)]`: a static class of yours whose string constants are the kinds the host can resolve to the id of a model; the library ships none |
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

## Pre-compile

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLitePreCompile` | `false` | `true` runs the generators before the compiler with the package's runner: see [pre-compile mode](precompile.md) |
| `ApiLitePreCompileOutputPath` | under `obj/` | the directory the runner writes to; it must be one the runner owns |
| `ApiLitePreCompileReadPeers` | `true` | under pre-compile the runner also runs the project's other generators, so that the values and members they add are read. `false`, in any case: it runs the ApiLite generators alone, on the package's compiler. MSBuild only, not a compiler-visible property |

## JSON

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLiteJson` | `jsonlite` | `jsonlite`: request bodies, `Outcome<T>` values and `[McpEnvelope]` results go through the codecs the generator emits with the embedded json.lite emitter (see [JSON](json.md)). `stj`: the System.Text.Json context path of 0.1.0-pre.5, kept for one release so a consumer can compare both outputs; it will be removed. |
| `JsonLiteRootAttributes` | empty | more codec roots: metadata names of attributes whose carriers (a type, or the declared type of a property, field or parameter) get a codec too |
| `JsonLiteNaming`, `JsonLiteEnumStyle`, `JsonLiteNameAttributes`, `JsonLiteIgnoreAttributes`, `JsonLiteStringEnumAttributes` | json.lite's defaults | passed to the emitter as json.lite documents them |

`JsonLiteRootAttributes` and `JsonLiteIgnoreAttributes` also decide which types and members the manifest of seen
members lists, so what the `APILITE031` warning compares: see [peer generators](peer-generators.md).

## Validation

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLitePublishValidation` | `false` | `true` or `false`, in any case. `true` asks that the schema keywords of `[Email]` (`format`), `[MinLength]` and `[MaxLength]` be published too. The OpenAPI body schema publishes the keywords of the other rules either way, and of these three with `true`; the `tools/list` argument schema does the same |
| `ApiLiteValidationErrors` | `first` | `first` or `list`, in any case. `list` asks for every failed rule in the answer: a REST body refusal answers `{"error":"<first message>","errors":[{"field","code","message"}]}`, and an MCP tool error keeps the first message as its text and adds `errors` to its envelope, with `"truncated":true` when there were more than 100 entries. Members whose paths read the same count as one entry, and `truncated` may then be left out. The entries are the failed declarative rules of the body and, after them, its missing required members with the code `required`; which ones REST and MCP list is under **Unreadable values** in the [configuration manual](configuration-manual.md). The first message is what `first` answers. A `[Check]` or `[Valid]` that follows another rule of its member is skipped when an earlier rule of that member failed |

Spaces around a value are ignored, and a property that is not set, empty or blank is its default. Any other value of
either property is the build error `APILITE046` (see [diagnostics](diagnostics.md)).

## Models, gates and audits

These are not build properties. A model, a gate, the facts type and the audit services are declared in the host's own
code with assembly attributes (`[assembly: ApiLiteModel]`, `[assembly: ApiLiteGate]`, `[assembly: ApiLiteFacts]`,
`[assembly: ApiLiteDenialAudit]` and `[assembly: ApiLiteWriteAudit]`), and a route token is the token of a declared
model. [Concepts](concepts.md#routes-models-and-gates) describes them. A project that declares none is not gated by any.

## Configured-map prose

The first sentence a `[McpConfiguredMap]` container publishes is not a build property, because an analyzer-config value
is cut at `#` or `;`. State it in assembly metadata, in the assembly that declares the container or in one it references:
`[assembly: AssemblyMetadata("Neemle.ApiLite.McpMapProse", "...")]` for the MCP schemas and
`[assembly: AssemblyMetadata("Neemle.ApiLite.OpenApiMapProse", "...")]` for the OpenAPI document. Without one, the
library's neutral sentence is published.

The defaults name types the runtime ships, except `ApiLiteResolvableKinds`, whose default names a class the library does
not ship, so a project with no `ApiLite*` property compiles unless a tool declares a `Resolved` access. The services the
declarations name are the host's own classes with no implementation in the library: an application registers each one
its routes and tools call, and `MapApiLite()` refuses to start without it.

## Switches

| Property | Effect |
| --- | --- |
| `ApiLiteRuntimeOnly` | `true`: the generator does not run in this project; it gets the runtime types only |
| `ApiLiteAllowGeneratorFailure` | `true`: a source generator that fails stays the compiler's warning `CS8785` instead of failing the build; the package adds `CS8785` to `WarningsAsErrors` otherwise (see [diagnostics](diagnostics.md#cs8785-a-generator-that-failed)) |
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
