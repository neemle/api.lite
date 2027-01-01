# Pre-compile mode

By default the generators run inside the C# compiler, like any source generator. A project can instead run them before
the compiler with the runner the package ships:

```xml
<PropertyGroup>
  <ApiLitePreCompile>true</ApiLitePreCompile>
</PropertyGroup>
```

The `ApiLitePreCompile` target (from `buildTransitive/Neemle.ApiLite.targets`):

1. writes the project's compile items, its references, the `ApiLite*` binding properties and the list of its
   analyzers, additional files and analyzer-config files to `obj/<configuration>/<tfm>/apilite-precompile/`;
2. runs `tools/runner/Neemle.ApiLite.Runner.dll` with the same inputs the compiler would give the generators, the
   project's other generators included (below);
3. adds the files the runner wrote (under `obj/<configuration>/<tfm>/generated/Neemle.ApiLite.Generator/`, or
   `ApiLitePreCompileOutputPath`) to the compilation.

The package's generator assembly stays among the project's analyzers. `ApiLitePreCompile` is a compiler-visible
property, so every generator in that assembly stands down inside the compiler: it writes no file and reports no
diagnostic, and the generated code exists once, as the runner's files. The analyzer in the same assembly still runs
(the diagnostic of [peer generators](peer-generators.md), APILITE031): the runner's output carries the manifest of the
members the generators saw, as it does in the compiler, and the analyzer compares it with the final symbols. A project
that does not run the generators at all (`ApiLiteRuntimeOnly=true`, or a package reached through another project)
loses the whole assembly, analyzer included.

For a project whose other generators add nothing the ApiLite generators read, the output is the same text the
compiler's own run would produce, but for the endpoint handlers under `ApiLiteJson=stj` (below); the package checks
compare the two. Where another generator does add such a value or member, the runner's output holds it and the
in-compiler output cannot, so the two differ by design.

Under `ApiLiteJson=stj` the runner writes each endpoint handler as a `RequestDelegate`. The files are ordinary source
to the compiler, so the request delegate generator (on with `PublishAot`) reads them; it cannot see the members the
System.Text.Json generator adds to the context a handler names, took the handler for a `Delegate` and intercepted a
call that binds as a `RequestDelegate` (`CS9144`). The in-compiler output is unchanged.

A build with the
mode off leaves the files of an earlier build out of the compilation, even where `ApiLitePreCompileOutputPath` puts
them inside the project; it deletes nothing. The output directory must be one the runner owns: with the mode on the
runner deletes the files in it that it did not write, and with the mode off the compiler's items under it are removed
from the compilation.

`ApiLitePreCompile` is read from MSBuild only (the project file, `Directory.Build.props` or `-p:`). A copy of the key in
a `.globalconfig` or `.editorconfig` could start the compiler's generators and the runner out of step, with no
generated output or with it twice, so such a file fails the build, whatever its value, its case and its separator (`=`
or `:`, with or without spaces) and before the compiler runs, with the error `PRECOMPILE007` (raised by the targets, not
by the runner). The check reads the analyzer-config files
present when it runs, which are the project's own, the ones found in its directories and the ones its props and targets
add before it; a target of the project that adds one between the check and the compiler is outside it.

The package hands `ApiLitePreCompile` and its other build properties to the compiler through the `.editorconfig` the SDK
generates for them. With `GenerateMSBuildEditorConfigFile` set to a value other than `true` (`false` or any other
text) the compiler's generators would not know the mode is on and would write the files the runner writes, so
`ApiLitePreCompile=true` together with it fails the build with `PRECOMPILE008`. The same value fails the build without
pre-compile too: the standalone `Neemle.JsonLite` generator is told to stand down through the same file, and without
it both generators emit the JSON codecs (`CS0101`, `CS0111`). The check runs in every project where the generators run
(a direct reference to the package and not `ApiLiteRuntimeOnly`); a project that does not run them is not checked.

The target hands the runner the build properties as a file with one property a line. A line break inside the value of
an `ApiLite*` or `JsonLite*` property would make the text after it a further property that the project never set, so it
fails the build with `PRECOMPILE009` (raised by the targets, not by the runner). A break that only ends a value adds
nothing and is accepted.

## Other generators

A generator that runs inside the compiler sees no other generator's output. The runner is not inside the compiler, so
it can: it runs every generator of the project but ApiLite's own, with the parse options, additional files and
analyzer-config options the compiler gives them (the file MSBuild generates from the build properties and the file
metadata included). The compilation they read has the project's optimization level (`Optimize`), overflow checking
(`CheckForOverflowUnderflow`), platform (`PlatformTarget`) and determinism (`Deterministic`), so a generator that
chooses what it adds by one of them adds what it adds in the compiler. The ApiLite generators then read the compile
items together with what those generators added.
A constant another generator declares, an enum member, a member of a partial type and a whole type are read as if they
were written in source. No generator has to know about ApiLite and none is named in the package.

- **Read only.** What another generator adds is not written to the output directory and not added to `@(Compile)`. The
  compiler runs that generator again, as it always does, so nothing is duplicated. Its trees are treated as generated:
  the project's nullable context does not reach them unless their text enables it.
- **The value the compiler will have.** The compiler shows the other generators the compile items and ApiLite's files.
  The runner therefore runs them again over both, and repeats until ApiLite's output stops changing, at most three
  times. When it does not stop, the build gets the warning `PRECOMPILE012` and ApiLite's output is the one without any
  other generator, which is what reading off gives.
- **Their diagnostics** are the compiler's to report; the runner repeats none.
- **A build can start to fail.** What is read is judged as if it were written in source. A value object or strongly
  typed ID that another generator completes (Vogen, StronglyTypedId) in a JSON body is refused with `JSONLITE004`;
  without reading it is written as `{}`, so its value is lost. `ApiLitePreCompileReadPeers=false` restores that
  output.

| Warning | Meaning |
| --- | --- |
| `PRECOMPILE010` | a generator of an analyzer assembly cannot be loaded, or was built for a compiler newer than the runner's; the others are read |
| `PRECOMPILE011` | a generator threw; the others are read |
| `PRECOMPILE012` | the other generators' output and ApiLite's depend on each other and do not settle; none is read |

The three are warnings: the build goes on, and fails only where warnings are errors. Set
`ApiLitePreCompileReadPeers` to `false` to read no other generator: the runner then runs the ApiLite generators alone,
on the compiler of the package, as 0.1.0-pre.12 did.

```xml
<PropertyGroup>
  <ApiLitePreCompileReadPeers>false</ApiLitePreCompileReadPeers>
</PropertyGroup>
```

**Build time.** Every pre-compile build loads the project's analyzers and runs their generators twice, whether or not
they add anything ApiLite reads; a generator that reads ApiLite's output adds one more run of each.

Measured in CI on a Linux machine with 4 cores and .NET SDK 10.0.405: a Web SDK host of 100 controllers, 500 actions
and 500 validated body records, with no generator besides the SDK's own, each number the median of 5 clean Release
builds.

| Build | Without request delegate generator | With `EnableRequestDelegateGenerator` |
|---|---|---|
| without pre-compile | 27.9 s | not measured |
| `ApiLitePreCompile`, `ApiLitePreCompileReadPeers=false` | 35.5 s | 36.2 s |
| `ApiLitePreCompile` | 42.4 s (+6.9 s, +19%) | 42.8 s (+6.6 s, +18%) |

**Limits.**

- The CI of this repository builds on Linux with the .NET 10 SDK. Windows was checked once, outside that CI, with
  `dotnet build` and with Visual Studio 18.13 MSBuild on the .NET SDKs 10.0.405 and 11.0.101; macOS and other Visual
  Studio versions are not verified. Where neither `$(RoslynTargetsPath)/bincore` nor the .NET SDK's `Roslyn/bincore`
  is found, the runner keeps the package's compiler, and a generator that needs a newer one, some of the SDK's own
  included, is `PRECOMPILE010`.
- An analyzer or additional file that a target adds after `ApiLitePreCompile` is not seen.
- The runner builds the compilation from the settings named above and the project's output type, nullable context and
  unsafe switch; the parse options from the language version, the symbols, the documentation switch and the interceptor
  namespaces. Another compiler setting (strong-name signing, `StartupObject`, the module name, warning levels and
  severities, `Features`) is not passed: a generator that chooses what it adds by one can give ApiLite a value the
  compiler does not get.
- A generator that does not give the same output for the same input can give ApiLite a value the compiler does not get.
- A generator that never returns, or that ends the process (a stack overflow, `Environment.FailFast`), cannot be
  contained in the runner: set `ApiLitePreCompileReadPeers=false`.
- The cost of IDE design-time builds, which run the runner too, and the runner's memory use are not measured.

## How the runner finds the compiler

The runner ships as its own assembly and runtimeconfig only. It carries no copy of the compiler, of
`Neemle.CSharpComposer`, of the json.lite emitter or of the generator. While it reads other generators, the target
passes it the SDK's compiler first, because a generator may be built for a compiler newer than the package's:
`$(RoslynTargetsPath)/bincore`, or the .NET SDK's `Roslyn/bincore` where that directory is missing, as under Visual
Studio. It then passes the directories of four restored packages and of the package's own generator folder:

- `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.Common`: the compiler;
- `Neemle.CSharpComposer`: the library the generator writes C# with;
- `analyzers/dotnet/cs` of `Neemle.JsonLite`: the JSON codec emitter the generator embeds;
- `analyzers/dotnet/cs` of `Neemle.ApiLite`: the generator assembly itself.

The compiler and Composer are declared dependencies of `Neemle.ApiLite` with compile assets only: NuGet restores them
and their paths are known to the build, but nothing of them is copied into the application's output.

Before the runner touches a compiler type it installs an assembly resolver over those directories. If an assembly cannot
be found the build stops with:

```
ApiLiteRunner : error PRECOMPILE006: cannot load <assembly>; probed <directories>. ...
```

The usual cause is a project that excludes the compile assets of `Microsoft.CodeAnalysis.CSharp` (for example
`ExcludeAssets="compile"` on a direct reference) or a feed that cannot restore it.

For a run by hand, the directories can also be given in the environment variable `APILITE_RUNNER_PROBE` (separated by
the platform path separator), for example to run the runner's own check:

```
APILITE_RUNNER_PROBE=<compiler lib dir>:<common lib dir>:<composer lib dir>:<generator dir> \
  dotnet tools/runner/Neemle.ApiLite.Runner.dll --self-test
```

## Errors the runner reports

| Id | Meaning |
| --- | --- |
| `PRECOMPILE000` | the runner was called without its three positional arguments |
| `PRECOMPILE001` | a generator threw |
| `PRECOMPILE002` | a generator emitted nothing although the sources declare what it writes for: an `[ApiController]` or `[McpToolHost]` type (a reference is probably missing), or a `[Grpc]` or `[Soap]` method (none of the marked methods gets an operation call, which [diagnostics.md](diagnostics.md) describes under APILITE069, or a reference is missing) |
| `PRECOMPILE003` | a compile item does not exist |
| `PRECOMPILE004` | a reference does not exist |
| `PRECOMPILE005` | a compile item does not parse |
| `PRECOMPILE006` | the compiler, Composer, the json.lite emitter or the generator could not be loaded from the given directories |
