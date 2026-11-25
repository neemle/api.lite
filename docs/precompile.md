# Pre-compile mode

By default the generators run inside the C# compiler, like any source generator. A project can instead run them before
the compiler with the runner the package ships:

```xml
<PropertyGroup>
  <ApiLitePreCompile>true</ApiLitePreCompile>
</PropertyGroup>
```

The `ApiLitePreCompile` target (from `buildTransitive/Neemle.Api.Lite.targets`):

1. writes the project's compile items, its references and the `ApiLite*` binding properties to
   `obj/<configuration>/<tfm>/apilite-precompile/`;
2. runs `tools/runner/Neemle.Api.Lite.Runner.dll` with the same inputs the compiler would give the generators;
3. adds the files the runner wrote (under `obj/<configuration>/<tfm>/generated/Neemle.Api.Lite.Generator/`, or
   `ApiLitePreCompileOutputPath`) to the compilation and removes the in-compiler generator for this project.

The output is the same text the compiler's own run would produce; the package checks compare the two.

## How the runner finds the compiler

The runner ships as its own assembly and runtimeconfig only. It carries no copy of the compiler, of
`Neemle.CSharpComposer` or of the generator. The target passes it the directories of three restored packages and of the
package's own generator folder:

- `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.Common`: declared dependencies of `Neemle.Api.Lite`
  with compile assets only, so they are restored and their path is known, but nothing is copied into the application's
  output;
- `Neemle.CSharpComposer`: a declared dependency, which the generator uses to write C#;
- `analyzers/dotnet/cs` of `Neemle.Api.Lite`: the generator assembly itself.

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
  dotnet tools/runner/Neemle.Api.Lite.Runner.dll --self-test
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
| `PRECOMPILE006` | the compiler, Composer or the generator could not be loaded from the given directories |
