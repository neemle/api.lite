# Review notes: the first snapshot of api.lite

This repository starts as a renamed, neutral copy of a library that was developed inside an application repository
(as `MiniApi`, package `Neemle.MiniApi` 0.1.1). These notes are for the reviewer of this first commit: what was renamed,
what was changed on purpose, what was deliberately left as it was, and how it was checked. Later commits are ordinary
development and are not described here.

## Name map

The rename is mechanical and driven by one map file (kind, old name, new name). The same map is used by the
equivalence check of the generated code and by the later switch of the application to this package.

| Kind | Old | New |
| --- | --- | --- |
| package | `Neemle.MiniApi` | `Neemle.ApiLite` |
| assembly / project folder | `ApiCore`, `MiniApiRuntime`, `ApiCoreRunner` | `Neemle.ApiLite.Generator`, `Neemle.ApiLite.Runtime`, `Neemle.ApiLite.Runner` |
| namespace | `MiniApi` and the application namespace that held `Outcome<T>`, `McpWire`, `McpArgs`, ... | `Neemle.ApiLite` |
| namespace | `MiniValidation` (legacy request-body validation) | `Neemle.ApiLite.Validation` (not the root namespace: `Required`, `MaxLength` and `MinLength` would clash with `System.ComponentModel.DataAnnotations`) |
| namespace | `MiniApi.Generated` | `Neemle.ApiLite.Generated` |
| generated file names | `MiniApi.Endpoints.g.cs`, `MiniApi.OpenApi.g.cs`, `MiniApi.McpTools.g.cs`, `MiniValidation.Validators.g.cs` | `ApiLite.Endpoints.g.cs`, `ApiLite.OpenApi.g.cs`, `ApiLite.McpTools.g.cs`, `ApiLite.Validators.g.cs` |
| build properties | `MiniApi_<Name>` | `ApiLite<Name>`; `MiniApi_IAccess` became `ApiLiteTenantAccess`, `MiniApi_IAccountStage` became `ApiLiteAccountStage` |
| build properties | `ApiCorePreCompile*`, `MiniApiRuntimeOnly`, `MiniApiVersion` | `ApiLitePreCompile*`, `ApiLiteRuntimeOnly`, `ApiLiteVersion` |
| diagnostics | `MINIAPI001`..`MINIAPI028`, category `MiniApi` | `APILITE001`..`APILITE028`, category `ApiLite` (numbers kept) |
| attributes | `RequireWorkspaceOwner`, `RequireWorkspaceMember`, `RequireWorkspaceOwnerOrPermission`, `McpAccountScope.WorkspaceArg` | `RequireTenantOwner`, `RequireTenantMember`, `RequireTenantOwnerOrPermission`, `McpAccountScope.TenantArg` |
| host contract | interface `IAccess` with `WorkspaceOwner`, `IsWorkspaceMember`, `CanAccessWorkspace`, `ProjectWorkspaceId`; `RequestFacts.WorkspaceId` | `ITenantAccess` with `TenantOwner`, `IsTenantMember`, `CanAccessTenant`, `ProjectTenantId`; `RequestFacts.TenantId` |

Besides the map rows, the rename applies a short list of source rules, each because the generator source spells a name
differently from the generated text the map is written for: the binding members behind `ApiLiteTenantAccess` and
`ApiLiteAccountStage`, the declarations of the four host contract members, `.Of(ctx).TenantId` as the generator writes
it, the old names inside identifiers (`MiniApiBindings` became `ApiLiteBindings`), and the defaults of the bindings
that named application types (they now name `Neemle.ApiLite.*`).

## Deliberate changes

- **One package, nothing third-party inside it.** The old package carried a copy of `Neemle.CSharpComposer` next to the
  generator and, under `tools/runner`, the C# compiler assemblies and a second Composer copy (about 4 MB). The new
  package holds only its own three assemblies. `Neemle.CSharpComposer` and `Microsoft.CodeAnalysis.CSharp` are declared
  NuGet dependencies:
  - Composer reaches the compiler through `buildTransitive/Neemle.ApiLite.targets` (`ApiLiteComposerAnalyzer`), which
    adds the restored Composer assembly to `@(Analyzer)` next to the generator, once.
  - Both are declared with compile assets only (`IncludeAssets="compile"`), so neither reaches an application's
    output; the pre-compile runner loads the compiler and Composer from the restored packages.
- **The pre-compile runner resolves its dependencies at run time.** It ships as its assembly and runtimeconfig, with no
  deps.json. Before it touches a compiler type it installs an assembly resolver over the directories the
  `ApiLitePreCompile` target passes to it (the restored compiler and Composer packages and the package's own generator
  folder). A runner that cannot load them stops with `error PRECOMPILE006` naming what it looked for. The generator is
  loaded from the package's analyzer folder, so pre-compile runs the very assembly the compiler would run.
- **No shell scripts.** The old `miniapi-pack.sh`, `pack-consumer.sh` and the demo's `smoke.sh` are gone. Packing is
  `dotnet pack`; the package checks and the consumer matrix are `scripts/PackCheck.cs`; the demo checks itself with
  `--check`; CI is `.github/workflows/ci.yml`.
- **No lock files and no runtime-identifier switch.** The old `Directory.Build.targets` enforced `packages.lock.json`
  and a `linux-musl-x64` restore graph for the application that consumed the library. Neither belongs to the library.
- **Release builds map source paths to `/_/`** (`PathMap` in `Directory.Build.props`), so the packed assemblies carry
  no path of the machine that built them. The old library got the same effect from `ContinuousIntegrationBuild`, which
  is now set on CI only.
- **The source digest is gone.** The old package carried `source.sha256` for a freshness check in the application
  repository. That check is replaced there by a provenance record of the packed commit.
- **Comments in the generated endpoint code were removed.** The endpoint template carried long explanatory comments
  about its origin; they are not emitted any more. Comments are trivia, so the generated code is unchanged token for
  token.
- **The application test assembly no longer sees the generator's internals.** `InternalsVisibleTo` names only
  `Neemle.ApiLite.Tests`.
- **The demo** keeps its controller, gains a `--check` mode (it calls itself over HTTP: REST, OpenAPI, MCP; last line
  `demo ok`) and explanatory comments, and restores the package from `artifacts/` into its own folder.

## Deliberately left as it was

- **Generated code is laid out by Neemle.CSharpComposer.** All four generators emit through Composer; the text
  templates and their engine are gone. The output differs from the template-era output in layout only: Composer
  braces every `if` body, adds parentheses the templates left implicit, writes no trailing comma after the last
  element of an initializer or switch expression, and the MCP dispatcher writes `!(x is { } v)` where the template
  wrote `x is not { } v`, because Composer 0.5.0 refuses a variable declared under `not`.
- **The defaults of three bindings name types the library does not ship yet** (`ApiLiteApiHelpers`,
  `ApiLiteTenantAccess`/`ITenantAccess`, `ApiLiteAccountStage`, plus `ApiLiteRequestFacts` and
  `ApiLiteProjectOfKinds`). A consumer that uses the endpoint generator sets them, as the demo does. Library-supplied
  defaults, `AddApiLite()`/`MapApiLite()`, a built-in MCP endpoint and a fail-closed start-up check come next.
- **Two data-access defaults are unchanged**: `ApiLiteActorEnter` still names an ORM hook and
  `ApiLiteUniqueViolationCatch` a PostgreSQL driver catch. Both become `none` together with the other defaults.
- **The route tokens are still `{workspaceId}` and `{projectId}`**, recognised by name, and the vocabulary inside
  generator code and messages still says "workspace" in places. Making the token names build properties is part of the
  defaults step.
- **`PermissionDenialAudit.WorkspaceId` and the `workspaceId` parameter of `IAuthorizer.HasPermissionAsync`** keep
  their names for now (runtime API; renamed with the defaults step).

## License

MIT, `Copyright (c) 2026 Neemle` (`LICENSE`). No third-party code is redistributed in the package, so there is no
third-party notices file; the two dependencies are restored by NuGet under their own licenses.

## Verification

Labels: DRIVEN = run for this snapshot, in a Linux container with the .NET SDK 10.0.404; READ = read from files.

- DRIVEN: the rename, run twice into two empty directories, gives byte-identical trees (one SHA-256 over every file's
  SHA-256), with no old name left (`MiniApi`, `MINIAPI`, `ApiCore`, `MiniValidation`, the old application namespace,
  lower-case forms, tracker keys) in any file text or path.
- DRIVEN: `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror`: 0 warnings, 0 errors.
- DRIVEN: the library tests: 268 passed, 0 failed. The test names equal the old library's 268 names once the name map
  is applied to them (the only differences are renamed namespaces, file names, diagnostic ids and binding keys).
- DRIVEN: the runner's self-test from its build output: PASS.
- DRIVEN: `dotnet pack` gives one package of 12 entries (about 0.5 MB unpacked; the old package was 4 MB): the three
  family assemblies, the two build files, the runner's runtimeconfig, README, LICENSE. Its nuspec declares
  `Neemle.CSharpComposer 0.5.0` and `Microsoft.CodeAnalysis.CSharp 4.8.0`, each with exclude
  `Runtime,Build,Native,Analyzers,BuildTransitive`, and `Microsoft.AspNetCore.App` as a framework reference. (The
  first snapshot declared Composer with exclude `Build,Analyzers`; it became compile-only in the commit that renamed
  the package to `Neemle.ApiLite`.)
- DRIVEN: `scripts/PackCheck.cs package artifacts`: PASS. Consumer rows: default reference (generator and Composer
  reached, no compiler assembly in the output), runtime-only, analyzer-only (fails on a missing runtime type, as it
  must), pre-compile (output equal to the in-compiler output), downstream of a consumer (no generator), a second
  library adding the same Composer path (green). The packed runner's self-test passes against the declared compiler
  (4.8.0, from the restored package) and against the SDK's own compiler; with nothing to load it stops with
  `PRECOMPILE006` and exit code 1.
- DRIVEN: four mutants of the package layout, each red for its own reason (re-embedding Composer under `tools/runner`,
  dropping the compiler dependency, dropping its `IncludeAssets="compile"`, dropping the Composer build target).
- DRIVEN: `scripts/PackCheck.cs demo-guard-self-test` and `demo-guard`: PASS.
- DRIVEN: `dotnet run --project demo -c Release -- --check`: chapters 1 to 4, then `demo ok`.
- DRIVEN: the consuming application's neutrality check over this tree and over the packed nupkg (file text, file
  names, package entries, UTF-8 and UTF-16 strings inside the assemblies): 0 findings. Its package-feed check over the
  packed directory: clean.
