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

- **Two stages.** The SDK image packs `Neemle.ApiLite` into `artifacts/`, as stage 2 of `docker/test/run.sh` does, and
  publishes the demo against that package. The final stage is `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`:
  Ubuntu with no shell, no package manager and no `curl`. §601.4 prefers a distroless final stage; the chiseled image
  is Microsoft's distroless .NET image, and it is the one the demo's runtime needs (ASP.NET).
- **Not NativeAOT.** The demo project sets `PublishAot` for its own `dotnet publish`, which needs a native toolchain
  the SDK image does not carry. The image publishes with `-p:PublishAot=false` (a command-line property, the project is
  not changed) and runs on the JIT runtime of the final image. The library itself is AOT-compatible, and stage 2 builds
  the demo with the AOT analyzers on.
- **Non-root.** `USER $APP_UID`: the chiseled image defines the user (1654), with no shell and no home. Port 8080 needs
  no privilege.
- **Health check.** `HEALTHCHECK CMD ["./ApiLiteDemo", "--health"]`, in exec form because the image has no shell. The
  demo probes itself (`demo/Health.cs`): it asks `/openapi.json` of the address it listens on (`ASPNETCORE_URLS`, a
  wildcard host read as the loopback of the container) and exits 0 on a 200, 1 otherwise or after 3 seconds.
- **Compose hardening.** The container's file system is read-only (the demo keeps its data in memory), every Linux
  capability is dropped, `no-new-privileges` is on, and an init process reaps children.
- **Build context.** `.dockerignore` leaves everything out and lets back in only what the build needs
  (`src/`, `demo/`, `nuget-local/`, `nuget.config`, `Directory.Build.props`, `global.json`, `README.md`, `LICENSE`), so
  no history, no earlier build output and no secret reaches the daemon.

## Pins and how to move them

The project never pins an exact version of an image: both base images are named by the major version only
(`mcr.microsoft.com/dotnet/sdk:10.0`, `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`), with no patch number and
no digest. The tags float within 10.0, so a rebuild takes the latest patch of the SDK and of the runtime.

**Deviation from the rulebook.** Floating major tags without a digest are the owner's decision ("Моє правило
головніше, так і лишити"), a deviation from §601.4 (images pinned to a specific minor/patch) and
from §804.1 (committed integrity evidence for an image). It is recorded on APIL-17 and APIL-21
and is not asked again.

- The SDK on the build stage's `FROM` line is the same tag `docker/test/Dockerfile` names.
  `tests/shell/apil17-demo-image-policy.sh` (run by stage `unit`) fails when the two differ, and when any `FROM` carries
  a patch number, a digest, `latest` or no tag.
- `docker pull` takes the newest image of a tag; a build that must see a newer patch than the cached one runs
  `docker build --pull` (or `docker compose build --pull`). The runtime a built image carries is in its config:
  `docker image inspect apilite-demo:local --format '{{json .Config.Env}}'` shows `DOTNET_VERSION`.

## What is checked

- `tests/shell/apil17-demo-image-policy.sh`, in stage `unit`, reads the files and requires: a multi-stage
  Dockerfile, every `FROM` (this one and the test image's) a major-version tag with no patch number and no digest, the
  chiseled ASP.NET final stage, the same SDK tag as the test image, a non-root `USER`, a `HEALTHCHECK` in exec form
  whose last argument is exactly `"--health"`, no `curl` or `wget`, an exec-form `ENTRYPOINT`, a `.dockerignore` that
  excludes by default and lets nothing secret in, the compose defaults above (loopback, port, read-only, capabilities)
  and an `.env` without a secret.
- The behaviour of the image (it builds, runs as UID 1654, reports `healthy`, answers REST and MCP calls on the
  published port) is the evidence on APIL-17: the commands are in its `automatedTests` field. The later stages
  (`curl-prod`, `prod`, APIL-18) automate it.
