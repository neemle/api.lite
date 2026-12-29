# Neemle.ApiLite

Source generators for ASP.NET Core: write a controller class once and the build turns it into minimal-API endpoints, an
OpenAPI document and MCP tools, with no reflection at run time (NativeAOT-friendly).

- One package: the generator, the small runtime the generated code calls, and an optional pre-compile runner.
- Two build-time dependencies, declared with compile assets only, restored by NuGet and never copied into the package
  or into your application's output: `Neemle.CSharpComposer` (the generator writes C# through it) and
  `Microsoft.CodeAnalysis.CSharp` (used by the pre-compile runner).
- Pre-release (0.x): names and generated shapes may change between versions.
- A static musl NativeAOT publish (`StaticExecutable=true`) needs `-p:StaticOpenSslLinking=true`, or the process ends at
  the first MCP event or webhook call with "No usable version of libssl was found". Without that property an application
  that calls `AddAuthentication` ends while it starts, with or without events. See the installation manual,
  "NativeAOT on Linux: OpenSSL".

Source, documentation and the demo: https://github.com/neemle/api.lite
