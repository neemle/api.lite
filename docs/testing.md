# Testing

Every test stage runs in Docker through one script; the host needs Docker (with Compose) and nothing else, not even a
.NET SDK.

```
docker/test/run.sh implemented   # stages 1 and 2: what a contributor runs before a change goes up
docker/test/run.sh all           # every stage in rulebook order; exits 3 while a stage is NOT RUN
docker/test/run.sh unit          # one stage
```

## Stages

The stages run in the order below and the first failure stops the run: a later stage never starts after one failed.

| # | Name (`run.sh` argument) | What runs | State |
| --- | --- | --- | --- |
| 1 | `unit` | `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror`, then every test of `tests/Neemle.ApiLite.Tests` | implemented |
| 2 | `integration` | the same strict build, the pre-compile runner's `--self-test`, `dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1`, `scripts/PackCheck.cs` `package artifacts`, `demo-guard-self-test` and `demo-guard`, then `dotnet run --project demo -c Release -- --check`, whose output must hold the line `demo ok` | implemented |
| 3a | AI eval | none: N/A, see below | N/A |
| 3 | `curl-dev` | curl suite against the dev/runtime demo image | not implemented (APIL-25) |
| 4 | Base UI | none: N/A, see below | N/A |
| 5 | UI | none: N/A, see below | N/A |
| 6 | `curl-prod` | the stage-3 curl suite against the production image | not implemented (APIL-18) |
| 7 | `prod` | the full stack with every curl test | not implemented (APIL-18) |

Until the test project is split (APIL-24), `unit` runs the whole of `tests/Neemle.ApiLite.Tests`, which holds both unit
and in-memory compilation tests, and `integration` runs the package and demo checks that build real consumers.

`implemented` runs `unit` then `integration`. `all` runs them too, then lists 3a, 4 and 5 as N/A and `curl-dev`,
`curl-prod` and `prod` as NOT RUN. A stage that does not exist yet is never reported as passed: `all` exits 3 while any
stage is NOT RUN, and naming such a stage (`run.sh curl-dev`) exits 4 with `NOT IMPLEMENTED`.

### Exit status

| Status | Meaning |
| --- | --- |
| 0 | every requested stage ran and passed |
| 1 | a stage failed; the failing stage and its own exit status are printed, and no later stage ran |
| 2 | usage error, or refused: run as root, or `docker` not on `PATH` |
| 3 | `all` only: every implemented stage passed, but at least one stage is NOT RUN, so the run is incomplete |
| 4 | a stage that is not implemented yet was requested by name |

## N/A record

- **Stages 4 and 5 (UI):** not applicable. The repository ships a library and a console demo with no user interface:
  nothing renders in a browser, so there is no UI to test. If a UI is ever added, these stages stop being N/A.
- **Stage 3a (AI eval):** not applicable. Nothing in the repository is an AI/LLM-backed surface in the sense of §701.7:
  the library generates MCP tool wrappers and schemas for a host, but contains no model call, prompt or model output it
  depends on. A change that adds such a surface makes stage 3a mandatory, after `integration` and before `curl-dev`.

## Where things go

| Path | Holds |
| --- | --- |
| `.dev-temp/test-results/<stage>/` | the stage's results: `unit.trx` (TRX) for `unit`, and one `<step>.log` per step for every stage. A stage's folder is emptied when the stage starts, and `implemented` and `all` empty every stage's folder before the first stage, so a stage that did not run has none. |
| `.dev-data/nuget/`, `.dev-data/nuget-http/` | the NuGet package and HTTP caches the container restores into, kept between runs |
| `bin/`, `obj/`, `artifacts/` | the build output and the packed package, in the working tree exactly as the `dotnet` commands write them on a host |

`.dev-data/` and `.dev-temp/` are gitignored. Coverage is not collected yet (APIL-15); the stages write TRX only.

## How it runs

`docker/test/run.sh` builds `docker/test/Dockerfile` (the .NET SDK image, pinned by digest), then starts one container
per stage with `docker/test/compose.yml`. The repository is mounted read-write at `/src`. The container runs as the
calling user's UID:GID, so every file it writes into the repository belongs to that user; `run.sh` refuses to run as
root. `HOME` and `DOTNET_CLI_HOME` are a folder inside the container that any UID can write, so nothing the SDK keeps
for itself lands in the repository. `run.sh` creates the mounted folders before a stage starts. Inside the container
`docker/test/stage.sh` runs the stage's steps under `set -euo pipefail`; each step's output goes through `tee` into its
log, and the step's own status decides.

The stages build into the same `bin/` and `obj/` as a build on the host. A host build in between is harmless (the next
restore inside the container rewrites `obj/`), but an IDE holding those folders open can slow a stage down.

### Online restore is required

The stages restore from nuget.org. `scripts/PackCheck.cs package` also restores its throwaway consumers into a fresh,
empty package cache on purpose (it checks what a first-time consumer gets), so no cache, `.dev-data/` included, makes a
stage work offline. Run the stages with network access.

### Updating the SDK image

The Dockerfile names the SDK as `mcr.microsoft.com/dotnet/sdk:<tag>@sha256:<digest>`; Docker uses the digest, which is
the digest of the multi-arch manifest list, so the same image is used on amd64 and arm64 hosts. To move to a newer SDK:

1. `docker pull mcr.microsoft.com/dotnet/sdk:<new tag>`
2. `docker image inspect mcr.microsoft.com/dotnet/sdk:<new tag> --format '{{json .RepoDigests}}'` and take the
   `sha256:` value (`docker buildx imagetools inspect mcr.microsoft.com/dotnet/sdk:<new tag>` shows the same digest
   with `MediaType` a manifest list, which confirms it is the multi-arch one).
3. Put the tag and the digest on the `FROM` line of `docker/test/Dockerfile`, and the tag in the `image:` name in
   `docker/test/compose.yml`.
4. Check that the new SDK still satisfies `global.json`, then run `docker/test/run.sh implemented` and commit the change
   together with its result.
