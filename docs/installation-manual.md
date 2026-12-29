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
version, the SHA-256 of the `.nupkg`, and the command that produced it. Check a copy against the record:

```
sha256sum nuget-local/Neemle.JsonLite.<version>.nupkg    # shasum -a 256 on macOS
```

The output must equal the `sha256=` line of `Neemle.JsonLite.source`. The version in the file name is the value of
`ApiLiteJsonLiteVersion` in `Directory.Build.props`.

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
using Neemle.ApiLite;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddApiLite();
var app = builder.Build();
app.MapApiLite();
```

`MapApiLite()` refuses to start, naming the service and the actions that need it, when an action needs an
`IAuthenticator`, `IAuthorizer` or a service that a model, gate or audit declaration names that is not registered, or a
controller constructor needs a service that is not. The library ships no `IAuthorizer` and no service of a declaration;
its only `IAuthenticator` is an internal facade over the providers configured with `options.Auth`, which counts as none
at start-up unless a provider is configured for that surface. It also refuses when `AddApiLite()` was not called, when
no generated API is registered, and when more than one MCP host is. The [README](../README.md) and
[concepts](concepts.md#the-host-contract) describe the host contract; a host that declares models also reads [migrating
to model declarations](migration-model-declaration.md).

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

Every other property (the binding types, the data-access hooks and the emitter's settings) has a default that lets a
project with no `ApiLite*` property compile, except `ApiLiteResolvableKinds`, which a tool with a `Resolved` access
needs. The models, gates, facts and audits are declared with assembly attributes, not with properties. They are in the
[configuration manual](configuration-manual.md#build-properties) and [build properties](build-properties.md).

## Check the installation

1. Build the project. A build that reports `PRECOMPILE00x` or `APILITE0xx` says which of the requirements above is not
   met ([diagnostics](diagnostics.md), [pre-compile mode](precompile.md)).
2. Start the application. `MapApiLite()` either serves `GET /openapi.json` and, with a `[McpToolHost]` class,
   `POST /mcp`, or throws with the list of the services it needs.
3. The repository's own proof is the demo: stage `integration` builds it against the packed package and runs
   `dotnet run --project demo -c Release -- --check`, which ends with `demo ok`. Its `ApiLiteDemo.csproj` is one
   `PackageReference` and no `ApiLite*` property ([demo README](../demo/README.md)).

## NativeAOT on Linux: OpenSSL

On Linux .NET does its cryptography and TLS with OpenSSL, which it loads when it first needs it. A static musl
executable (`StaticExecutable=true`, for a `FROM scratch` image) cannot load a shared library, so the publish succeeds,
the application starts, and the process ends with `No usable version of libssl was found` at the first such call. It
cannot be caught.

What of this package makes such a call:

- MCP events (`McpOptions.Events`): the built-in event source (its random key and event ids, and the HMAC of every
  cursor), so publishing an event, `events/poll` and `events/stream`;
- `events/unsubscribe` with MCP events on: the subscription id (SHA-256) it computes for an authenticated caller, also
  in an application that delivers by poll only;
- webhook delivery: the subscription id of `events/subscribe`, the signature of every message (HMAC-SHA256), random ids
  and challenges, and the HTTPS of the default client.

The calls are `RandomNumberGenerator.Fill`, `SHA256.HashData`, `HMACSHA256.HashData`, `IncrementalHash` with HMAC and
the TLS of `SocketsHttpHandler`; `CryptographicOperations.FixedTimeEquals` and `ZeroMemory` and `Guid.NewGuid` need no
OpenSSL. Your own code and ASP.NET Core have calls of their own: HTTPS in either direction, and an application that
calls `AddAuthentication` (as one with an `AspNetAuthenticationProvider` does) ends while it starts.

Link OpenSSL into the executable:

```
dotnet publish -c Release -r linux-musl-x64 -p:PublishAot=true -p:StaticExecutable=true -p:StaticOpenSslLinking=true \
  -p:InvariantGlobalization=true
```

The demo publishes with `InvariantGlobalization=true` too: its executable has no ICU, and every culture is the invariant
one.

With `StaticOpenSslLinking` the publish compiles .NET's OpenSSL shim, and with .NET 10 (seen with the NativeAOT compiler
10.0.16) the command above prints three warnings for any application, with or without this package: cmake's
"Manually-specified variables were not used by the project: CLR_CMAKE_TARGET_UNIX" and clang's `-Wunused-value` twice in
`pal_ssl.c` (lines 1020 and 1021). They come from the SDK's C sources, and `TreatWarningsAsErrors` does not fail the
publish on them. The demo silences exactly these three ([the demo image](demo-image.md), "What is silenced, and why").

The build machine needs `cmake` and the OpenSSL headers and static libraries, on Alpine
`apk add cmake openssl-dev openssl-libs-static`. The executable then holds that OpenSSL: an OpenSSL fix reaches it only
when the build machine has the fixed packages and the application is published again. In a container build, a cached
`apk add` layer keeps the old libraries: build with `docker build --pull --no-cache`.

HTTPS calls also need the certificates of the authorities to trust, which a `FROM scratch` image does not have: without
them a webhook subscription answers `tls_error`. Copy the bundle into the final stage, here from an Alpine build stage
with `ca-certificates`:

```dockerfile
COPY --from=build /etc/ssl/certs/ca-certificates.crt /etc/ssl/cert.pem
```

or put it elsewhere and name it in `SSL_CERT_FILE`.

The demo links OpenSSL this way ([the demo image](demo-image.md)); its image has no certificate bundle, as the demo
makes no HTTPS call. A publish that is not static loads the `libssl` of the image it runs on and needs no
`StaticOpenSslLinking`; HTTPS calls need the certificate bundle there too.

## Protected-resource metadata of the MCP surface

`MapApiLite()` serves the protected-resource metadata document of RFC 9728 with `GET` when the application has an MCP
host (a `[McpToolHost]` class) and an MCP provider (`options.Auth.Mcp`) is `oauth2` or `openIdConnect`, or has
`ResourceMetadata`. The document is public: it asks for no authentication and is sent with
`Cache-Control: public, max-age=3600`. Its URL and its `resource` member come from two options, never from the request:

```csharp
options.PublicBaseUrl = "https://api.example/prefix";
options.McpPath = "/mcp";
```

`PublicBaseUrl` ends where `McpPath` begins: a prefix that a reverse proxy, a path base or a route group adds belongs to
`PublicBaseUrl` and is not repeated in `McpPath`. With the values above the resource is
`https://api.example/prefix/mcp` and the document is at
`https://api.example/.well-known/oauth-protected-resource/prefix/mcp`. A `PublicBaseUrl` that already ends in the
`McpPath` is not refused: `https://api.example/mcp` with `McpPath` `/mcp` publishes `https://api.example/mcp/mcp`.

- **Route groups.** The document is mapped at the origin root also when `MapApiLite()` is called on a route group; the
  group's prefix is not put in front of it. Two route groups that answer the same host and each call `MapApiLite()` map
  the document twice on one path, and each `GET` on it then fails with `500`. One `MapApiLite()` call is the supported
  use.
- **Reverse proxy.** The document's path starts at the origin root, outside the prefix. A proxy that routes by prefix
  must forward `/.well-known/oauth-protected-resource/<prefix>/<mcp path>` to the application unchanged.
- **Start-up.** `MapApiLite()` refuses to start an MCP host until `PublicBaseUrl` is set when an MCP provider is marked
  `AsResourceServer()`, is `oauth2` or `openIdConnect`, or has `ResourceMetadata`. The marker alone asks for the option
  and serves no document.
- **Authorization servers.** They are published only from `ResourceMetadata.AuthorizationServers`; the authorization,
  token, refresh and OpenID Connect URLs of a descriptor are never written. With none, the document has no
  `authorization_servers` member. The MCP authorization specification requires at least one there, so set it for MCP
  clients.
- **Scopes.** `scopes_supported` lists the scopes of `ResourceMetadata` and of the OAuth flows, except `offline_access`,
  which the MCP authorization specification asks a server not to list there.
- **Upgrading.** An application that maps its own `GET` route on exactly this path, and has a provider for which the
  library serves the document, must remove that route: with two identical `GET` routes each `GET` on the path fails with
  `500` (an ambiguous match). A route the application maps on the path for every method, or a wider route that also
  covers it, such as a catch-all, does not fail: the library's route answers `GET` instead of it. This holds for routes
  left at the default order. `WithOrder` on the application's route decides instead: with a lower order the
  application's route answers `GET`, and with a higher order it is never reached for `GET` on this path.
- **Token audience.** The library currently checks no token audience for any provider, those marked
  `AsResourceServer()` included, until APIL-148 adds the check. Until then the application's provider must refuse a
  token that was not issued for this resource.

## When the restore or the build fails

- The restore finds `Neemle.ApiLite` or `Neemle.JsonLite` nowhere: the feed folder is not in `nuget.config`, or a
  package source mapping does not map the package to it.
- A build with `PRECOMPILE006`: the runner could not load the compiler, Composer, the json.lite emitter or the generator
  from the given directories.
- A build with `PRECOMPILE007`: `ApiLitePreCompile` is stated in a `.globalconfig` or `.editorconfig`.
- A build with `PRECOMPILE008`: `GenerateMSBuildEditorConfigFile` is set to a value other than `true`.
- A build with `PRECOMPILE009`: a build property the generators read holds a line break with text after it, under
  `ApiLitePreCompile=true`; write its value on one line.
- `APILITE029`: `ApiLiteJson` names neither `jsonlite` nor `stj`; the `jsonlite` path is used.
- `APILITE046`: `ApiLitePublishValidation` or `ApiLiteValidationErrors` holds a value it does not accept.
- `CS0101` or `CS0111` on the JSON codecs: the standalone `Neemle.JsonLite` generator and this package's both emit,
  which is the `PRECOMPILE008` case above.
- `MapApiLite()` throws at start: a service an action or controller needs is not registered, or no generated API is
  registered.
