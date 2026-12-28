# Pre-compile mode

By default the generators run inside the C# compiler, like any source generator. A project can instead run them before
the compiler with the runner the package ships:

```xml
<PropertyGroup>
  <ApiLitePreCompile>true</ApiLitePreCompile>
</PropertyGroup>
```

The `ApiLitePreCompile` target (from `buildTransitive/Neemle.ApiLite.targets`):

1. writes the project's compile items, its references and the `ApiLite*` binding properties to
   `obj/<configuration>/<tfm>/apilite-precompile/`;
2. runs `tools/runner/Neemle.ApiLite.Runner.dll` with the same inputs the compiler would give the generators;
3. adds the files the runner wrote (under `obj/<configuration>/<tfm>/generated/Neemle.ApiLite.Generator/`, or
   `ApiLitePreCompileOutputPath`) to the compilation.

The package's generator assembly stays among the project's analyzers. `ApiLitePreCompile` is a compiler-visible
property, so every generator in that assembly stands down inside the compiler: it writes no file and reports no
diagnostic, and the generated code exists once, as the runner's files. The analyzer in the same assembly still runs
(the diagnostic of [peer generators](peer-generators.md), APILITE031): the runner's output carries the manifest of the
members the generators saw, as it does in the compiler, and the analyzer compares it with the final symbols. A project
that does not run the generators at all (`ApiLiteRuntimeOnly=true`, or a package reached through another project)
loses the whole assembly, analyzer included.

The output is the same text the compiler's own run would produce; the package checks compare the two. A build with the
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

## How the runner finds the compiler

The runner ships as its own assembly and runtimeconfig only. It carries no copy of the compiler, of
`Neemle.CSharpComposer`, of the json.lite emitter or of the generator. The target passes it the directories of four
restored packages and of the package's own generator folder:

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
| `PRECOMPILE002` | a generator emitted nothing although the sources declare an `[ApiController]` or `[McpToolHost]` type (a reference is probably missing) |
| `PRECOMPILE003` | a compile item does not exist |
| `PRECOMPILE004` | a reference does not exist |
| `PRECOMPILE005` | a compile item does not parse |
| `PRECOMPILE006` | the compiler, Composer, the json.lite emitter or the generator could not be loaded from the given directories |
