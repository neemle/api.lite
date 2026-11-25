# Neemle.Api.Lite

Source generators for ASP.NET Core: write a controller class once and the build turns it into minimal-API endpoints, an
OpenAPI document and MCP tools, with no reflection at run time (NativeAOT-friendly).

- One package: the generator, the small runtime the generated code calls, and an optional pre-compile runner.
- Two declared dependencies, restored by NuGet and never copied into the package: `Neemle.CSharpComposer` (the
  generator writes C# through it) and `Microsoft.CodeAnalysis.CSharp` (compile-time only, used by the pre-compile runner).
- Pre-release (0.x): names and generated shapes may change between versions.

Source, documentation and the demo: https://github.com/neemle/api.lite
