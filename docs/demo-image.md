# The demo as a container

The demo (`demo/`) also ships as a production-style container image, built from `docker/demo/Dockerfile`, and a root
`docker-compose.yml` that runs it. It exists so that the demo, the library's proof that the packed package works on its
own, can be started with one command, and so that the later stages that call it over HTTP (APIL-18, APIL-25) have an
image to call.

## Run it

From the repository root, with Docker running:

```
docker compose up --build
```

The demo answers on `http://127.0.0.1:5088`. Stop it with `docker compose down`. The same calls as in
[the demo README](../demo/README.md) work against it, for example:

```
curl -s -X POST http://127.0.0.1:5088/api/v1/items -H 'content-type: application/json' \
  -d '{"name":"bolts","quantity":3}'
curl -s http://127.0.0.1:5088/openapi.json
```

`docker compose ps` shows `healthy` once the health probe has passed.

### The port and the address

Two variables, read from the root `.env` (committed, safe defaults, no secret) or from the environment:

| Variable | Default | Meaning |
| --- | --- | --- |
| `APILITE_DEMO_PORT` | `5088` | the host port the demo is published on |
| `APILITE_DEMO_BIND` | `127.0.0.1` | the address it is published on: this machine only; `0.0.0.0` is every interface |

`APILITE_DEMO_PORT=5290 docker compose up -d` publishes it on 5290. Inside the container the demo always listens on
8080. The demo accepts one fixed bearer token, `demo-token` (`demo/Auth.cs`), so keep the default address unless the
network is one you trust.

## What the image is

The production image is one fully static NativeAOT executable and nothing else: no shell, no package manager, no libc,
no shared library, no `curl`. The development build stays on the JIT runtime (stage `curl-dev`), and the same curl suite
runs against both, so the behaviour is known to be equal in either form (see [What is checked](#what-is-checked)).

- **Two stages.** The build stage is `mcr.microsoft.com/dotnet/sdk:10.0-alpine` (the test image's SDK tag plus
  `-alpine`: the musl toolchain NativeAOT needs for a static executable is on Alpine). It adds `clang`, `build-base`,
  `cmake`, `zlib-dev`, `zlib-static`, `openssl-dev` and `openssl-libs-static` with `apk`, packs `Neemle.ApiLite` into
  `artifacts/` as stage 2 of `docker/test/run.sh` does, and publishes the demo. The final stage is `FROM scratch`: the
  empty image, which §601.4 prefers to any distroless one.
- **The publish.** `dotnet publish demo/ApiLiteDemo.csproj -c Release -r <rid> -p:PublishAot=true
  -p:StaticExecutable=true -p:StaticOpenSslLinking=true -p:InvariantGlobalization=true`. The runtime identifier is chosen from the machine that
  builds: `linux-musl-x64` on x86-64 (the production image, and the CI runner), `linux-musl-arm64` on an arm64 Docker
  host. The arm64 branch exists only so that the same Dockerfile builds on an Apple Silicon machine, where NativeAOT
  cannot cross-compile under amd64 emulation; the musl-x64 build is proven by the CI run of stages 6 and 7 only, and no
  claim is made about arm64 beyond the evidence of APIL-161 and APIL-202 (one build, run on arm64).
- **OpenSSL inside the executable.** `StaticOpenSslLinking` links the build stage's OpenSSL into the binary (why:
  [installation manual](installation-manual.md#nativeaot-on-linux-openssl)). A plain rebuild reuses the cached `apk add`
  layer and its old libraries; take an OpenSSL fix with
  `docker build --pull --no-cache -f docker/demo/Dockerfile -t apilite-demo:local .`, or
  `docker compose build --pull --no-cache`. CI job `6 curl-prod` logs the version and licence of the OpenSSL packages of
  its build (`tests/AotOpenSslProbe`). The image holds no CA certificate bundle: the demo delivers events by poll
  only and makes no HTTPS call. An application that does needs a bundle in its final stage.
- **Static, and checked.** The next `RUN` fails the build when the executable has a program interpreter (`PT_INTERP`) or
  a needed library (`DT_NEEDED`), read with `readelf`. A dynamic binary therefore never reaches the image.
- **One file.** The final stage copies `/out/ApiLiteDemo` to `/app/ApiLiteDemo` and nothing else: the `.dbg` symbols
  and the static-web-assets manifest of the publish folder stay in the build stage. Stages 6 and 7 list the files of the
  running container (`docker export`) and fail on anything but that file and the entries Docker creates in every
  container.
- **Globalization: the one real difference between the dev and the prod form.** The static binary is published with
  `InvariantGlobalization=true`, so it has no ICU and every culture is the invariant one. The JIT build that stage
  `curl-dev` runs (`dotnet build demo -c Release` in the test image) is not invariant: the test image has `libicu` and
  sets no invariant switch, and `demo/Directory.Build.props` does not import the repository's `Directory.Build.props`
  (which sets the property for the library projects), so that file's `InvariantGlobalization` never reaches the demo.
  The curl suite shows no difference (the same 81 cases pass in stages 3, 6 and 7), but the two forms are not
  identical in culture handling, and a deployment that needs another culture does not get it from this image.
- **Publish warnings: none.** `demo/Directory.Build.props` does not import the repository's file either, so the
  repository's `TreatWarningsAsErrors` does not reach the demo. The publish line of the Dockerfile therefore sets
  `-p:TreatWarningsAsErrors=true` itself, with the NuGet audit warnings (`NU1901` to `NU1904`) exempt as in the
  repository's file: a trim or AOT warning (`IL2xxx`, `IL3xxx`) fails the build (a reachable
  `Type.GetType(string).GetMethods()` added to the demo stops the build with `IL2057` as an error, in the analyzer and
  again in the compiler when the analyzers are off). A warning of the native compile does not fail it, so a green image
  build alone is no proof. CI checks the output instead: job `6 curl-prod` builds this Dockerfile with a consumer's
  validation rules added to the demo (`tests/AotValidationProbe/run.sh`) and fails at any warning line of the publish
  step, whoever printed it (`tests/AotValidationProbe/warnings.sh`; the audit warnings pass).
- **What is silenced, and why (APIL-228).** `StaticOpenSslLinking` makes the publish compile .NET's OpenSSL shim, C
  sources that the NativeAOT compiler package of the SDK carries, and with .NET 10 that compile prints three warnings:
  cmake's "Manually-specified variables were not used by the project: CLR_CMAKE_TARGET_UNIX" (.NET's script passes a
  variable the shim does not read) and clang's `-Wunused-value` at `pal_ssl.c` lines 1020 and 1021 (two unused
  parameters cast with `(void*)`). None is of this library or of the demo, and the code is not changed. The publish step
  writes a two-statement cmake file that reads that one variable and adds `-Wno-unused-value` to `pal_ssl.c` alone, and
  hands it to the shim's configure as `CMAKE_EXTRA_ARGS=-DCMAKE_PROJECT_INCLUDE=<file>`. .NET's `build-local.sh`
  appends that variable to its one cmake command; this is how the script is written, not a documented setting, so a
  later SDK may change it, and the CI check then fails.
- **Licence texts.** The image holds none, as it holds no file but the executable: whoever distributes a built image
  supplies the licence texts of what is linked into it (.NET, musl, zlib and OpenSSL among it).
- **Non-root.** `USER 1654`, a number: a scratch image has no passwd file, so a name or the chiseled image's `APP_UID`
  cannot resolve. Port 8080 needs no privilege.
- **Health check.** `HEALTHCHECK CMD ["./ApiLiteDemo", "--health"]`, in exec form because the image has no shell. The
  demo probes itself (`demo/Health.cs`): it asks `/openapi.json` of the address it listens on (`ASPNETCORE_URLS`, a
  wildcard host read as the loopback of the container) and exits 0 on a 200, 1 otherwise or after 3 seconds. Stages 6
  and 7 read the health test the image declares and run exactly that command; an image that declares another one fails.
- **No diagnostics variable.** `DOTNET_EnableDiagnostics=0`, which the chiseled image set, is gone: a NativeAOT binary
  has no diagnostic server to switch off.
- **Compose hardening.** The container's file system is read-only (the demo keeps its data in memory), every Linux
  capability is dropped, `no-new-privileges` is on, and an init process reaps children (Docker injects `docker-init`,
  so the scratch image needs none).
- **Build context.** `.dockerignore` leaves everything out and lets back in only what the build needs
  (`src/`, `demo/`, `nuget-local/`, `nuget.config`, `Directory.Build.props`, `global.json`, `README.md`, `LICENSE`), so
  no history, no earlier build output and no secret reaches the daemon.

## Pins and how to move them

The project never pins an exact version of an image: the SDK is named by the major version only
(`mcr.microsoft.com/dotnet/sdk:10.0-alpine` for the demo, `mcr.microsoft.com/dotnet/sdk:10.0` for the test image), with
no patch number and no digest. The final stage is `scratch`, which is not pulled and has no version. The tag floats
within 10.0, so a rebuild takes the latest patch of the SDK, and with it the NativeAOT compiler
(`Microsoft.DotNet.ILCompiler`) the SDK names.

**Deviation from the rulebook.** Floating major tags without a digest are the owner's decision ("Моє правило
головніше, так і лишити"), a deviation from §601.4 (images pinned to a specific minor/patch) and
from §804.1 (committed integrity evidence for an image). It is recorded on APIL-17 and APIL-21
and is not asked again. The `apk add` of `clang`, `build-base`, `cmake`, `zlib-dev`, `zlib-static`, `openssl-dev` and
`openssl-libs-static` in the build stage names no package version either: the same decision applied to packages
(APIL-202), and the packages are in the build stage only, so nothing of them reaches the image except what the linker put
into the one executable (zlib and OpenSSL code among it).

- The SDK tag of the build stage is the tag `docker/test/Dockerfile` names, plus `-alpine`.
  `tests/shell/apil17-demo-image-policy.sh` (run by stage `unit`) fails when it is not, and when any `FROM` but the
  final `FROM scratch` carries a patch number, a digest, `latest` or no tag.
- `docker pull` takes the newest image of a tag; a build that must see a newer patch than the cached one runs
  `docker build --pull` (or `docker compose build --pull`). The image has no separate runtime, so its config carries no
  `DOTNET_VERSION`; its id (`docker image inspect apilite-demo:local --format '{{.Id}}'`) names the exact binary, and
  stages 6 and 7 log it in `image-info.log`.

## What is checked

- `tests/shell/apil17-demo-image-policy.sh`, in stage `unit`, reads the files and requires: a multi-stage
  Dockerfile, every `FROM` (this one and the test image's) a major-version tag with no patch number and no digest
  except the final `FROM scratch`, the build stage's SDK equal to the test image's plus `-alpine`, a publish with
  `-p:PublishAot=true`, `-p:StaticExecutable=true`, `-p:StaticOpenSslLinking=true` with the `apk` packages it needs,
  `-p:InvariantGlobalization=true` and a `linux-musl-x64` (or
  `linux-musl-arm64`) runtime identifier, the `readelf` check for `INTERP` and `NEEDED`, a final stage with no `RUN` and
  one `COPY` of `/out/ApiLiteDemo`, a numeric non-root `USER`, a `HEALTHCHECK` that is exactly `CMD ["./ApiLiteDemo",
  "--health"]`, an `ENTRYPOINT ["./ApiLiteDemo"]`, no `curl` or `wget`, a `.dockerignore` that excludes by default and
  lets nothing secret in, the compose defaults above (loopback, port, read-only, capabilities) and an `.env` without a
  secret. It also refuses a table of mutants of the files (each one change: the chiseled or another final image, a `RUN` or a
  second `COPY` in the final stage, a dynamic or JIT publish, a missing `readelf` check, a wrong SDK tag, a wrong
  health check or entrypoint, a root user), each for the reason it names.
- `tests/AotOpenSslProbe/run.sh` (CI job `6 curl-prod`) calls what needs OpenSSL in images built with this Dockerfile:
  `events/poll`, `events/unsubscribe` and `--check` of the demo, one process per cryptography API, and a signed webhook
  verification over HTTPS with and without a CA bundle.
- Stage `curl-prod` (6) builds this Dockerfile and runs the stage-3 curl suite against the image, unchanged; stage
  `prod` (7) runs it against `docker compose up --build`. Both read the image's declared health test and run it, list
  the files of the container and fail on any but the binary, and log the image's id, platform, user, entrypoint, health
  test, size and files in `image-info.log`. The suite is the same file set as in stage `curl-dev`, which runs the demo on
  the JIT runtime, so a response that differed between the two forms would fail the later stage.
- The behaviour of the image (it builds, runs as UID 1654, reports `healthy`, answers REST and MCP calls on the
  published port) was first the evidence on APIL-17 (commands in its `automatedTests` field); stages 6 and 7 (APIL-18)
  automate it.
