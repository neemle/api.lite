# Installation manual

How to get Neemle.ApiLite into an application: where the package comes from, which feeds a project needs, how to
reference it, the two ways the generators run (inside the compiler, or before it with the packaged runner), and how to
check the result. Every setting is in the [configuration manual](configuration-manual.md); building the package
itself is in the [development manual](development-manual.md).

## What you need

- the .NET 10 SDK and a project that targets `net10.0`: the package's runtime is `lib/net10.0` and its dependencies are
  one `net10.0` group;
- the ASP.NET Core shared framework: the package declares a framework reference to `Microsoft.AspNetCore.App`, so a
  class library that references it gets it too;
- the package itself, `Neemle.ApiLite`, and the three packages it declares (below), from feeds the project can reach.

The package is pre-release (0.x): names, generated shapes and build properties may change between versions. The
repository builds it from source into `artifacts/`, and its `nuget.config` maps the id `Neemle.ApiLite` to that folder;
this manual does not rely on the package being available from any other feed.

## The package and what it declares

One package, `Neemle.ApiLite`, holding the generators (`analyzers/dotnet/cs`), the runtime (`lib/net10.0`), the build
files (`buildTransitive/`) and the pre-compile runner (`tools/runner/`). It carries no copy of a dependency. It
declares:

- `Neemle.CSharpComposer`, compile assets only: the generators write C# through it, and a target of the package hands
  the restored assembly to the compiler next to the generator;
- `Microsoft.CodeAnalysis.CSharp`, compile assets only: the pre-compile runner loads the compiler from the restored
  package;
- `Neemle.JsonLite`, all assets: the JSON runtime (`JsonCodec<T>`), the emitter the generator binds to, and its own
  build files.

None of the compile-only packages is copied into an application's output. The versions are the properties
`ApiLiteComposerVersion`, `ApiLiteRoslynVersion` and `ApiLiteJsonLiteVersion` in the repository's
`Directory.Build.props`; the packed nuspec states them and `scripts/PackCheck` compares the two.

## Get the package

From a checkout of the repository, stage `integration` of the test script packs it:

```
docker/test/run.sh integration
```

That leaves `artifacts/Neemle.ApiLite.<version>.nupkg`, and exactly one such file, because the target
`ApiLiteCleanPackageOutput` deletes this package's earlier files from `artifacts/` before every pack. Take the file from
there, or put it on any folder feed. `<version>` is the property `ApiLiteVersion`; see
[versioning](configuration-manual.md#versioning).

## Feeds

A project needs the folder that holds `Neemle.ApiLite.<version>.nupkg`, a feed that holds `Neemle.JsonLite` at the
version `ApiLiteJsonLiteVersion` names, and nuget.org for `Neemle.CSharpComposer` and `Microsoft.CodeAnalysis.CSharp`.
The repository takes `Neemle.JsonLite` from its `nuget-local` folder, and its own `nuget.config` is the model:

```xml
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="artifacts" />
    <add key="nuget-local" value="nuget-local" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Neemle.ApiLite" /></packageSource>
    <packageSource key="nuget-local"><package pattern="Neemle.JsonLite" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
```

In an application outside the repository, point `local` and `nuget-local` at the folders that hold the two `.nupkg`
files (a path in `value` is relative to the `nuget.config` that holds it). If a `packageSourceMapping` is in force,
each of the three sources must map the packages above, or the restore finds the package nowhere.

## The nuget-local feed

`nuget-local/` is the folder the repository's `nuget.config` maps `Neemle.JsonLite` to. It holds that package as a
`.nupkg` and a `Neemle.JsonLite.source` file that records where the package came from: the library, the commit, the
version, the SHA-256 and the SHA-512 (base64, as nuget.org shows it) of the `.nupkg`, and the command that
produced it. `scripts/PackCheck` compares four of those lines with the package: `version` with
`ApiLiteJsonLiteVersion`, `sha256` and `sha512` with the digests of the `.nupkg`, and `commit` (40 lowercase
hexadecimal digits) with the commit the package's own `.nuspec` names in its `<repository>` element. A line that is
missing, written twice or different fails the check, and the check's self-test plants each of those faults. The
`library` and `command` lines are notes for a reader. Check a copy against the record yourself:

```
sha256sum nuget-local/Neemle.JsonLite.<version>.nupkg    # shasum -a 256 on macOS
openssl dgst -sha512 -binary nuget-local/Neemle.JsonLite.<version>.nupkg | base64
```

The first output must equal the `sha256=` line of `Neemle.JsonLite.source`, the second the `sha512=` line (a base64
text, which may wrap on some systems: join it into one line). The version in the file name is the value of
`ApiLiteJsonLiteVersion` in `Directory.Build.props`.

`Neemle.CSharpComposer` is restored from nuget.org, so the folder holds no copy of it, but it holds the record
`Neemle.CSharpComposer.source`: the library, the version, the licence and the SHA-256 and SHA-512 of the `.nupkg`
(the nuspec of 0.7.1 names no source commit). `scripts/PackCheck` compares `version` with `ApiLiteComposerVersion`, and
`license`, `sha256` and `sha512` with the `.nupkg` the restore left in the package cache of the run
(`NUGET_PACKAGES`, else `~/.nuget/packages`), the package the build used. It does not read nuget.org, so it proves that
the restored package is the one recorded, not that the record equals the registry. Changing `ApiLiteComposerVersion`
means changing this record in the same commit.

## Reference the package

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Neemle.ApiLite" Version="VERSION" />
  </ItemGroup>
</Project>
```

Replace `VERSION` with the version of the package you took from the feed (the `<version>` of its file name). The
example is well-formed XML; a `<` is not allowed inside an attribute value.

The generators run only in a project that references the package directly. Two ways to reach the package give the
runtime types and no generated code:

- a project that gets it through another project (a `ProjectReference` to a consumer);
- `ApiLiteRuntimeOnly=true` on a direct reference.

A reference that takes the analyzer alone, without the package's runtime types, does not compile; `PackCheck package`
builds such a consumer and requires it to fail.

Declare a controller and host it:

```csharp
builder.Services.AddApiLite();
var app = builder.Build();
app.MapApiLite();
```

`MapApiLite()` refuses to start, naming the service and the actions that need it, when an action needs an
`IAuthenticator`, `IAuthorizer`, `ITenantAccess` or `IPermissionDenialAudit` that is not registered, or a controller
constructor needs a service that is not. The library ships none of the four on purpose. It also refuses when
`AddApiLite()` was not called, when no generated API is registered, and when more than one MCP host is. The
[README](../README.md) and [concepts](concepts.md#the-host-contract) describe the host contract.

## How the generators run

### Inside the compiler (the default)

Nothing to set. The generators are analyzers of the package: they run in every build of the project, write
`ApiLite.*.g.cs` files into the compilation (the list is in [concepts](concepts.md)) and report `APILITE###`
diagnostics ([diagnostics](diagnostics.md)). Two requirements:

- `GenerateMSBuildEditorConfigFile` must be unset or `true`. The package hands its options to the compiler through the
  `.editorconfig` the SDK generates; any other value fails the build with `PRECOMPILE008` in a project where the
  generators run.
- the package must be referenced directly, as above.

### Before the compiler (pre-compile)

```xml
<PropertyGroup>
  <ApiLitePreCompile>true</ApiLitePreCompile>
</PropertyGroup>
```

The target `ApiLitePreCompile` of the package writes the project's compile items, references and `ApiLite*` options to
`obj/<configuration>/<tfm>/apilite-precompile/`, runs `tools/runner/Neemle.ApiLite.Runner.dll` with them, and adds the
files the runner wrote (to `obj/<configuration>/<tfm>/generated/Neemle.ApiLite.Generator/`, or to
`ApiLitePreCompileOutputPath`) to the compilation. The generators inside the compiler then stand down, so the generated
code exists once, and the output is the same text the compiler's own run would write. Details, the diagnostics the
runner reports and the by-hand run are in [pre-compile mode](precompile.md). What to know for an installation:

- the runner has no compiler of its own: it is given the restored `Microsoft.CodeAnalysis.CSharp` and
  `Microsoft.CodeAnalysis.Common`, `Neemle.CSharpComposer`, the `Neemle.JsonLite` analyzers and the package's generator
  folder. A project that excludes the compile assets of `Microsoft.CodeAnalysis.CSharp` stops the build with
  `PRECOMPILE006`; a feed that cannot restore the package fails the restore before the runner starts;
- set `ApiLitePreCompile` in the project file, `Directory.Build.props` or with `-p:` only. The same key in a
  `.globalconfig` or `.editorconfig` fails the build with `PRECOMPILE007`. The value is `true` in any case, and nothing
  else turns the mode on (`yes` and `on` do not);
- the runner runs where the generators would: not with `ApiLiteRuntimeOnly=true`, and only in a project that
  references the package directly;
- `GenerateMSBuildEditorConfigFile` other than `true` fails the build with `PRECOMPILE008` here too;
- `ApiLitePreCompileBefore` (default `NeemleRewrite;CoreCompile`) names the targets the runner target runs before.

## The ApiLite build properties

Properties are set in the project file, in a `Directory.Build.props`, or with `-p:`. The ones that matter at
installation:

| Property | Default | Effect |
| --- | --- | --- |
| `ApiLiteRuntimeOnly` | not set | `true`: the generators do not run in this project; it gets the runtime types only |
| `ApiLitePreCompile` | not set | `true`: run the generators with the packaged runner before the compiler |
| `ApiLitePreCompileOutputPath` | `obj/<cfg>/<tfm>/generated/Neemle.ApiLite.Generator/` | where the runner writes |
| `ApiLitePreCompileBefore` | `NeemleRewrite;CoreCompile` | the targets the runner target runs before |
| `ApiLiteJson` | `jsonlite` | the JSON path: `jsonlite`, or the temporary `stj` |
| `GenerateMSBuildEditorConfigFile` | the SDK's | leave it unset or `true` |

With the mode on the runner deletes the files in its output folder that it did not write, so
`ApiLitePreCompileOutputPath` must name a folder that nothing else uses.

Every other property (the binding types, the route tokens, the data-access hooks and the emitter's settings) has a
default that lets a project with no `ApiLite*` property compile. They are in the
[configuration manual](configuration-manual.md#build-properties) and [build properties](build-properties.md).

## Check the installation

1. Build the project. A build that reports `PRECOMPILE00x` or `APILITE0xx` says which of the requirements above is not
   met ([diagnostics](diagnostics.md), [pre-compile mode](precompile.md)).
2. Start the application. `MapApiLite()` either serves `GET /openapi.json` and, with a `[McpToolHost]` class,
   `POST /mcp`, or throws with the list of the services it needs.
3. The repository's own proof is the demo: stage `integration` builds it against the packed package and runs
   `dotnet run --project demo -c Release -- --check`, which ends with `demo ok`. Its `ApiLiteDemo.csproj` is one
   `PackageReference` and no `ApiLite*` property ([demo README](../demo/README.md)).

## When the restore or the build fails

- The restore finds `Neemle.ApiLite` or `Neemle.JsonLite` nowhere: the feed folder is not in `nuget.config`, or a
  package source mapping does not map the package to it.
- A build with `PRECOMPILE006`: the runner could not load the compiler, Composer, the json.lite emitter or the generator
  from the given directories.
- A build with `PRECOMPILE007`: `ApiLitePreCompile` is stated in a `.globalconfig` or `.editorconfig`.
- A build with `PRECOMPILE008`: `GenerateMSBuildEditorConfigFile` is set to a value other than `true`.
- `APILITE029`: `ApiLiteJson` names neither `jsonlite` nor `stj`; the `jsonlite` path is used.
- `CS0101` or `CS0111` on the JSON codecs: the standalone `Neemle.JsonLite` generator and this package's both emit,
  which is the `PRECOMPILE008` case above.
- `MapApiLite()` throws at start: a service an action or controller needs is not registered, or no generated API is
  registered.
