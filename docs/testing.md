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

- **1, `unit`**: the runner's own shell tests (`tests/shell`, see below), then
   `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror` and every test of `tests/Neemle.ApiLite.UnitTests`.
   Implemented.
- **2, `integration`**: the same strict build, every test of `tests/Neemle.ApiLite.IntegrationTests`, the pre-compile
   runner's `--self-test`,
   `dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1`, `scripts/PackCheck` with
   `package artifacts`, `demo-guard-self-test` and `demo-guard`, then `dotnet run --project demo -c Release -- --check`,
   whose output must hold the line `demo ok`. Implemented.
- **3a, AI eval**: N/A, see below.
- **3, `curl-dev`**: the curl suite against the dev/runtime demo image. Not implemented (APIL-25).
- **4, Base UI** and **5, UI**: N/A, see below.
- **6, `curl-prod`**: the stage-3 curl suite against the production image. Not implemented (APIL-18).
- **7, `prod`**: the full stack with every curl test. Not implemented (APIL-18).

The tests are three projects under `tests/` (APIL-24):

- `Neemle.ApiLite.UnitTests`: the generators' output read as source and diagnostics, and the runtime and runner classes
  called directly.
- `Neemle.ApiLite.IntegrationTests`: tests that compile the generated code, load it and run it through the ASP.NET and
  MCP pipeline (the endpoint runtime harness, the generated binders, the MCP serving), and the ones that start real
  `dotnet` subprocesses (the package-cleanup tests).
- `Neemle.ApiLite.TestSupport`: the harness both share (the in-memory generator driver, the endpoint runtime
  harness, the host stubs, the subprocess helpers, the peer test doubles) and the fixtures of the bindings tests. It
  holds no test. Its
  assembly keeps the file name `Neemle.ApiLite.Tests.dll`, because the harness and one registration test add that file
  to the references of the sources they compile and the product grants its internals to that name; the product also
  grants them to the two test assemblies, and TestSupport grants its own internals to them
  (`tests/Neemle.ApiLite.TestSupport/AssemblyInfo.cs`). `tests/Neemle.ApiLite.Tests/EmissionRegister.txt` stays where it
  was, because `EmissionContractTests` names that path.

Every stage writes `list-tests.log`, the names of the tests the stage's project holds; the union of the two logs is the
list of every test, which a move of tests must leave unchanged.

`implemented` runs `unit` then `integration`. `all` runs them too, then lists 3a, 4 and 5 as N/A and `curl-dev`,
`curl-prod` and `prod` as NOT RUN. A stage that does not exist yet is never reported as passed: `all` exits 3 while any
stage is NOT RUN, and naming such a stage (`run.sh curl-dev`) exits 4 with `NOT IMPLEMENTED`.

### Exit status

| Status | Meaning |
| --- | --- |
| 0 | every requested stage ran and passed |
| 1 | a stage failed; the failing stage and its own exit status are printed, and no later stage ran |
| 2 | usage error, or refused before any container starts (the list follows the table) |
| 3 | `all` only: every implemented stage passed, but at least one stage is NOT RUN, so the run is incomplete |
| 4 | a stage that is not implemented yet was requested by name |

Status 2 refusals: run as root; a group id that is not a number; `docker` not on `PATH` or `docker info` unreadable;
rootless Docker or user-namespace remapping; an output folder (`.dev-temp`, `.dev-data`, `artifacts` and the folders
the stages make in them) that is a symbolic link or not a folder. When the container finds such a folder after the run
has started, that stage fails (status 1) with the same message.

## CI

`.github/workflows/ci.yml` has one job per implemented stage, `unit` and then `integration`, in that order. Each job
runs `docker/test/run.sh <stage>` on an `ubuntu-latest` runner and nothing else: the workflow installs no .NET SDK and
runs no `dotnet` command on the runner. A job `needs` the one before it, so the first failing stage stops the run and
the later jobs are skipped (§701.5). Each job's log starts with the SDK and runtimes of its stage (see "The SDK each
run used"). There is no separate demo job: the demo's `--check` is the last step of `integration`, after the pack, in
the same container, as it is locally. `all` is not run in CI, because it exits 3 while a stage is NOT RUN. The coverage
gate (APIL-15) and the stages `curl-dev`, `curl-prod` and `prod` (APIL-25, APIL-18) join as jobs when they exist. The
job names (`1 unit`, `2 integration`) replace `1 build and test`, `2 package` and `3 demo`: a branch-protection rule
that requires the old names has to be changed with this workflow.

## N/A record

- **Stages 4 and 5 (UI):** not applicable. The repository ships a library and a console demo with no user interface:
  nothing renders in a browser, so there is no UI to test. If a UI is ever added, these stages stop being N/A.
- **Stage 3a (AI eval):** not applicable. Nothing in the repository is an AI/LLM-backed surface in the sense of §701.7:
  the library generates MCP tool wrappers and schemas for a host, but contains no model call, prompt or model output it
  depends on. A change that adds such a surface makes stage 3a mandatory, after `integration` and before `curl-dev`.

## Security tests (§701.4)

Every security test carries `[SEC][UC-###]` at the start of its display name, `###` being the use case of the
requirements-of-record spec whose statement it checks. They are the files named `Sec*Tests.cs` in
`tests/Neemle.ApiLite.UnitTests` (runtime classes called directly, generator output and diagnostics) and in
`tests/Neemle.ApiLite.IntegrationTests` (generated code compiled, loaded and run through the endpoint or MCP host); the
doubles they share are the `Sec*.cs` files of `tests/Neemle.ApiLite.TestSupport`.

A test that says "the action did not run" reads the action's own counter, not the response: the fixture declares a
public static class `Marker` with `Calls`, its actions increment it, `SecEndpoints.SendAsync` resets it before a request
and returns it as `Response.Ran`, and every refusal test has a positive control in the same fixture that shows the path
is reachable. Every guard a test claims is also removed in a product mutant that must turn the test red, and for
authentication, admission and permission the order of the checks is swapped as well.

The counter is a static of the fixture's assembly, so the tests of one class run one after the other (xunit's default
inside a class) and a test that serves requests concurrently must not read it.

Each §701.4 class, whether it applies, and where it is tested:

- Injection of hostile text into JSON (error bodies, JSON-RPC errors, OpenAPI, `tools/list`, masks): applies;
  `SecErrorBodyEscapingTests`, `SecProseInjectionTests`, `SecMcpHostInputTests`.
- Injection of tool-call markup into prose: applies; `SecMcpMarkupLeakGateTests`, `SecMcpProseGateHostTests`.
- SQL, NoSQL, LDAP and command injection: N/A, the library has no datastore, query language or interpreter at run time.
- Auth bypass (missing or failing authenticator, fail-closed start-up): applies; `SecRestAuthenticationTests`,
  `SecMcpEndpointAuthenticationTests`, `SecStartupFailClosedTests`, `SecGeneratedStartupTests`.
- Token tamper, expiry and replay: N/A, the host owns `IAuthenticator` and its tokens; the library never reads one.
- Authorization escalation and cross-tenant isolation: applies; `SecTenantIsolationTests`, `SecPermissionGateTests`,
  `SecAuthorizationBuildGuardTests`, `SecOpenApiSecurityDeclarationTests`. The route template is read by one reader
  that the tenant and scope hooks, APILITE040 and the OpenAPI parameters share, read against ASP.NET Core's own route
  parser: `SecRouteTokenReaderTests`, `SecRouteTokenFormsTests`, `SecRouteTokenNameParityTests`,
  `SecRouteTokenFalsePositiveTests`, `SecRouteFixtureValidityTests` (unit) and `SecRouteTokenOpenApiTests`
  (integration). A template row that ASP.NET Core refuses (an unescaped inner brace) is scanner-only and labelled so.
- Input abuse (nested, malformed, non-UTF-8, null bytes, boundaries): applies; `SecRestBodyAbuseTests`,
  `SecJsonLiteValueBodyTests`, `SecMcpJsonRpcFramingTests`, `SecMcpFramingOrderTests`,
  `SecConfiguredMapBodyTests`, `SecRestConfiguredMapTests`, `SecJsonLiteAdapterGuardTests`,
  `SecJsonTextBoundaryTests`, `SecMcpHostEntryPointTests`
  (a request document that is not an object is `-32600`, text that is not valid is `-32700`; on the framing a method
  that is neither a string nor null is `-32600` with id `null`, after the `-32700` check).
- Input differences that are recorded, not changed: a repeated key in a configured map is refused by MCP and is
  last-wins on REST; `[Email]` is a presence check (a non-empty string without `@` is refused, any other string passes),
  not address validation, so its refusal text "must be a valid email" says more than the check does.
- Memory and speed budgets of the input readers: `PerfJsonTextWidthTests` (`JsonText.IsWellFormed` keeps one traversal
  frame per open container, so that state follows the depth of a document, not its width; each string and member name
  is decoded once into a transient string, so allocation follows the decoded text and the peak the largest token) and
  `PerfRouteTokenReaderTests` (the route reader allocates nothing per character of a template).
  `R2RouteTokenCompositeControls` is a reviewer control that the route reader agrees with ASP.NET Core's parser on
  composite templates.
- Oversized body: N/A as a library limit, the body is bounded by the host's server limit (UC-003); the tests pin that
  the server's limit exception, early or after part of the body was read, is not swallowed by any body reader
  (`SecRestBodyAbuseTests`, `SecMcpJsonRpcFramingTests`, `SecConfiguredMapBodyTests`).
- Mass assignment and parameter pollution: applies; `SecRestBodyAbuseTests`, `SecMcpHostInputTests`,
  `SecMcpGeneratedHostTests`, `SecRestAuthenticationTests`, `SecTenantIsolationTests`.
- Rate limiting, brute force: N/A, the library keeps no per-caller state; the admission stage is the host's.
- Header abuse: only `Content-Type` is read, on REST bodies (`SecRestBodyAbuseTests`) and on `POST /mcp` (`415`,
  `SecMcpEndpointAuthenticationTests`); the library neither reads nor writes host, CORS or security headers, so those
  are N/A.
- Path traversal: N/A, the library opens no file at run time.
- Peer-added members the validators cannot see (UC-021): applies; `SecPeerAddedRuleSignalTests`.
- Memory (registry accumulation, per-request retention): applies; `SecStartupFailClosedTests`,
  `SecRequestRetentionTests`.
- UC-015 and UC-016 (build and package): N/A for xunit, `Runner --self-test` and `scripts/PackCheck` cover them.

Not tested here, because the behaviour is being added elsewhere (APIL-27): authorization and the admission stage on
MCP tool calls, and the answer when the admission stage denies a REST request (UC-004 S3, UC-006, UC-009, UC-010).

## Where things go

- `.dev-temp/test-results/<stage>/`: the stage's results, `unit.trx` (TRX) for `unit` and one `<step>.log` per step
  for every stage. A stage's folder is emptied when the stage starts, and `implemented` and `all` empty every stage's
  folder before the first stage, so a stage that did not run has none.
- `.dev-data/nuget/`, `.dev-data/nuget-http/`: the NuGet package and HTTP caches the container restores into, kept
  between runs.
- `bin/`, `obj/`, `artifacts/`: the build output and the packed package, in the working tree where the `dotnet`
  commands write them.

A test that starts a nested process (the pack-clean tests' `dotnet msbuild`) gives it
`APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS` seconds (a whole number from 1 to 900, default 180; `compose.yml` forwards the
variable into the container from the caller's environment, `run.sh` does not set it, and any other value fails the
test before the process starts). The process runs in its
own process group, and the harness stops that group: on a timeout the whole group is killed, and the failure shows the
partial output and whether any process of the group survived. A descendant that leaves the group (`setsid`,
`setpgid`) is out of scope; containing those would need a cgroup or a container of its own. There is no retry.

`compose.yml` sets `init: true`, so the container has an init process that reaps orphans. Without one, a member of the
killed group that is a zombie is not reaped, and `BoundedProcess.Dispose` waits for the group to be empty for up to 10 s
before it gives up.

`.dev-data/` and `.dev-temp/` are gitignored. Coverage is not collected yet (APIL-15); the stages write TRX only.

## How it runs

`docker/test/run.sh` builds `docker/test/Dockerfile` (the .NET SDK image, by its major version) under the name described
in "The test image name" below, then starts the stages' containers with `docker/test/compose.yml`. The repository is
mounted read-write at `/src`. The container runs as the calling user's UID:GID, so every file it writes into the
repository belongs to that user. `run.sh` takes the UID from bash's own read-only `EUID` and refuses root; it refuses a
group id from `id -g` that is not a plain number, and `stage.sh` refuses root inside the container the same way. `HOME`
and `DOTNET_CLI_HOME` are a folder inside the container that any UID can write, so nothing the SDK keeps for itself
lands in the repository.

`run.sh` changes nothing in the repository on the host: it validates, then only starts containers and reads their exit
statuses. Deleting earlier results, creating the output folders (`.dev-temp/test-results/<stage>`, the two NuGet caches,
`artifacts/.demo-packages`) and writing every log happen inside a test container, through `docker/test/stage.sh`
(`clean`, `prepare`, `log`, `sdk` and `run`). This matters for symbolic links. `run.sh` refuses an output folder that is
a link before any container starts, and `stage.sh` checks the same folders again right before it changes anything. A
link swapped in after a check is resolved inside the container, whose only view of the host is the repository mounted at
`/src`, so no deletion or write can reach a host path outside the repository. A check on the host followed by a deletion
on the host could not promise that: the path could change between the two.

Inside the container `stage.sh run` runs the stage's steps under `set -euo pipefail`; each step's output goes through
`tee` into its log, and the step's own status decides. The shell tests' output is written by a second container
(`stage.sh log`) that reads it from a pipe.

Builds happen only in the container (§601.2): every stage rebuilds `bin/`, `obj/` and `artifacts/` in the working tree
from inside its container, restoring into `.dev-data/`. Do not build on the host between runs; run the stage again
instead.

### The test image name

`run.sh` computes the image name once and every container of the run uses it. In CI (`CI` is exactly `true`, which
GitHub Actions sets) it is `apilite-test:local`. Anywhere else it is `apilite-test:<digest>-<folder>`: the first 32 hex
digits of the SHA-256 of the repository's physical path (symbolic links resolved, so a link and the real path name one
worktree), then the repository's folder name in lower case, every byte outside `a-z 0-9 . _ -` turned into `-` (the
cleaning is byte-wise, so a two-byte letter becomes two dashes), cut to 40 bytes. Git worktrees of this repository on
one host therefore each have an image of their own, and a run in one cannot re-tag the image another is running in. Two
runs in the same worktree still share one tag, the same outputs (`bin/`, `obj/`, `artifacts/`, `.dev-temp/`) and the
same logs: run one at a time per worktree. `run.sh` refuses (exit 2, before any docker call) a repository path that
contains a newline, because a command substitution would drop a newline that ends a folder name and `worktree<newline>`
would be taken for its sibling `worktree`; it also refuses outside CI when `sha256sum` (or `shasum`) is missing, fails,
or does not print 64 lowercase hex digits. The images of removed worktrees stay until `docker image rm`; list them with
`docker images apilite-test`.

### The SDK each run used

A result has to say which SDK it came from. The base image floats on its major version (the owner's decision), so a
later run can resolve to a newer patch. Right after it prepares a stage, `run.sh` runs
`stage.sh sdk <stage>`, which prints `dotnet --version` and `dotnet --list-runtimes` as resolved inside the container
and keeps them in `.dev-temp/test-results/<stage>/sdk-info.log`. It runs before the shell tests, so a run that fails
early still names its SDK. Every command that writes a log (a step of `stage.sh run`, `sdk`, and `log`) refuses a log
that is a symbolic link, with exit 2. The check and the open are two steps, so a link planted between them is not
caught here; it can reach only what the container sees, which is the mounted repository (§601.2).

### Rootless Docker and user-namespace remapping are not supported

The ownership guarantee rests on the container's UID being the host UID. Under rootless Docker or a daemon with
`userns-remap`, a container UID maps to a different host UID, so the files the stages write would belong to someone
else. `run.sh` reads `docker info` and refuses (exit 2) when its security options name `rootless` or `userns`, rather
than leave wrongly owned files in the repository. Run the stages with a rootful daemon without remapping (Docker
Desktop, or Docker Engine in its default mode).

### The runner's own tests

`tests/shell` holds shell tests of `run.sh` and `stage.sh` themselves. Stage `unit` runs each first, in a throwaway
container of the same image with no network and the repository mounted read-only:

- `apil13-result-boundary.sh`, as container user 1000:1000: with `.dev-temp` a symbolic link to a folder outside a copy
  of the repository (inside the container's own temporary folder), `run.sh unit` must refuse and delete nothing there.
- `apil13-root-refusal.sh`, as container UID 0: `run.sh` and `stage.sh` must refuse root with exit 2 even when a
  function named `id` claims another UID; `rm`, `mkdir`, `cd`, `docker`, `dotnet` and `tee` are replaced with
  functions that do nothing, so nothing runs if a script did not refuse.
- `apil13-boundary-round-two.sh`, as container user 1000:1000: a stand-in `docker` swaps `.dev-temp`, or the unit
  results folder, for a link to an outside folder after `run.sh` has checked it; `run.sh` must neither delete there
  nor write a log there. It covers the host side only: its stand-in `docker` runs no container.
- `apil17-demo-image-policy.sh`, as container user 1000:1000: the policy of the production demo image
  (`docker/demo/Dockerfile`, `.dockerignore`, `docker-compose.yml`, `.env`), read from the files; see
  [demo-image.md](demo-image.md).
- `apil13-stage-boundary.sh`, as container user 1000:1000: the container side. With `.dev-temp`,
  `.dev-temp/test-results` or the unit results folder a link to an outside folder, `stage.sh` `clean`, `prepare`,
  `log` and `run` must each refuse with exit 2 and touch nothing outside; with real folders, `prepare`, `log` and
  `clean` must do their job.
- `apil21-test-image-tag.sh`, as container user 1000:1000: with a stand-in `docker` that records the image each call
  names, `run.sh unit` gives every container of one run the tag the test computes itself another way (the whole tag:
  32 hex digits of the SHA-256 of the physical path, the cleaned name); two worktrees get different tags and one
  worktree the same tag twice when `CI` is unset, empty, `false`, `1` or `True`; a link and its target get one tag;
  `CI=true` gives `apilite-test:local` for every path; hostile folder names (long, non-ASCII inside the first 40
  bytes, dots and dashes) and two paths whose SHA-256 starts with the same 48 bits still give valid, distinct tags.
- `apil21-path-refusals.sh`, as container user 1000:1000: a repository path with a newline (at the end of the folder
  name, inside the path, in a link's name, in a link target's name) is refused with exit 2 before any docker call,
  while its sibling without the newline runs; a hash command that fails, prints nothing, prints garbage, too few
  digits or capitals is refused; in CI the hash command is never asked.
- `apil21-run-sequence.sh`, as container user 1000:1000: the docker calls of `run.sh unit`, `integration` and
  `implemented` are exactly image build, (clean,) prepare, sdk, the shell tests (unit only: every file of
  `tests/shell`, started and logged once, between sdk and run) and run, in that order.
- `apil21-sdk-info.sh`, as container user 1000:1000: with a stand-in `dotnet`, `stage.sh sdk` writes the version and the
  runtimes to the console and to `sdk-info.log`, fails when either `dotnet` call fails and refuses an unprepared or
  unknown stage.
- `apil21-sdk-log-link.sh`, as container user 1000:1000: a log that is a symbolic link is refused (exit 2, the
  refusal text) by `stage.sh sdk` and by `stage.sh log`, nothing is written through it and `dotnet` is not started.
- `apil21-tag-collision.sh`, as container user 1000:1000: two paths with the same CRC-32, the same length and the same
  folder name get different tags; each run must exit 0 and record a tag of the right form.

Each script ends with a `PASS <name>: ...` line when every check held, and the stage writes it into
`.dev-temp/test-results/unit/shell-<name>.log`, so the log carries positive evidence and not only the absence of a
failure. `run.sh` and `stage.sh` read the list of output folders from one file, `docker/test/output-dirs.sh`; a shell
test that copies one of them into a fixture copies that file too.

### The throwaway consumers

`scripts/PackCheck package` builds small consumers of the packed package, each in its own folder with its own
build properties, and a consumer fails the stage with a code that names the arm. Every consumer build runs under one
deadline of 300 s; a build that is still running at its end is killed and the stage fails with
`CONSUMER_BUILD_DEADLINE <letter>` (a hang is the host, the feed or the compiler, and later consumers would wait as
long). Three of them prove the peer-added-member diagnostic (APILITE031, [peer generators](peer-generators.md)); the
sources they build are in `tests/PackConsumer`.

- **Consumer H, a peer that materializes its members.** A synthetic peer written in MSBuild alone, a target that copies
  one source file into `@(Compile)`, completes a partial REST body with a `[Required]` property and a partial
  `[McpTool]` body-shape class with a property and the longer constructor that binds it. The target runs before the
  compiler; a second build with `ApiLitePreCompile=true` runs it before the `ApiLitePreCompile` target. Both builds
  treat warnings as errors. Codes: `CONSUMER_H_BUILD` (the build failed), `CONSUMER_H_FALSE_POSITIVE` (an APILITE031
  for a member the generators saw), `CONSUMER_H_VALIDATOR` (no validator rule for the member), `CONSUMER_H_SCHEMA` (the
  OpenAPI schema does not list it as required), `CONSUMER_H_CODEC` (the JSON codec does not write the member with
  `WritePropertyName` under its wire key, or the key is not in the name table the reader matches, or the codec spells
  it another way as well),
  `CONSUMER_H_MCP` (the tool schema does not list the argument or the wrapper does not bind it); the same four text
  checks on the runner's files in the pre-compile build fail as `CONSUMER_H_PRECOMPILE (<kind>)`. The runtime half is
  `MaterializedPeerRuntimeTests`, in the unit stage.
- **Consumer I, a generator in the same compiler run.** A synthetic peer generator (`tests/PackConsumer/Peer`) adds one
  property to a partial REST body and to a partial `[McpTool]` shape in the compiler run, in default mode. Codes:
  `CONSUMER_I_PEER` (the peer did not build or added the wrong number of trees), `CONSUMER_I_COUNT` (not exactly one
  APILITE031 per type), `CONSUMER_I_LOCATION` (not at the source declaration), `CONSUMER_I_MESSAGE` (the message does
  not name the member), `CONSUMER_I_OTHER` (another diagnostic besides APILITE031), `CONSUMER_I_WARNASERROR` (APILITE031
  promoted to an error does not fail the build with those two errors alone), `CONSUMER_I_PRAGMA` and
  `CONSUMER_I_EDITORCONFIG` (a `#pragma` or an `.editorconfig` severity of `none` does not leave the build clean). A
  peer that cannot be built or restored fails the run with `CONSUMER_I_PEER`: it is never skipped, and the arms of
  consumer J, which need the same peer, then do not run.
- **Consumer J, the same peer under the other build modes.** With `ApiLitePreCompile=true`: `CONSUMER_J_COUNT` (not
  exactly one APILITE031 per type at its source declaration, or another diagnostic), `CONSUMER_J_EQUAL` (the runner's
  files and the default-mode files differ in name or text, or the compiler wrote a file) and `CONSUMER_J_RUNNER` (the
  runner prints other diagnostics than it does with no peer; the oracle is a json.lite build property the runner
  refuses, so an empty list on either side fails too). With `ApiLiteRuntimeOnly=true`, and with the package
  reached through another project, the peer present: `CONSUMER_J_RUNTIMEONLY` (an APILITE031, an analyzer exception, a
  generated ApiLite file, or no peer tree at all, which would make the silence an empty build).

The other consumers (A to G) and the guards report as well. A consumer build that was expected to succeed and failed
is reported in one form, `CONSUMER <row>: build exit <n>` with the last 30 lines of the build output, where `<row>` is
the consumer's letter and its name (`A default reference`, `B ApiLiteRuntimeOnly=true`, `D ApiLitePreCompile=true`,
`D stand-down value <value>`, `D late precompile selection`, `E downstream of a consumer`, `F an executable consumer`,
`G a second library adds the same Composer analyzer path`, `I ...` and `J ...`). The codes that name what a consumer
found:

- `CONSUMER_A` (the default reference emitted none of the generated files it should, the standalone json.lite
  generator emitted codecs beside the embedded emitter, or a compiler assembly reached the consumer's output).
- `CONSUMER_B` (`ApiLiteRuntimeOnly=true` still emitted generated files) and `CONSUMER_B_ANALYZER` (it left the
  package's analyzer assembly in the compiler's list, or loaded the analyzer anyway); `CONSUMER_B_NO_SDK_CONFIG` (a
  runtime-only project without the SDK's generated `.editorconfig` was refused, which it must not be).
- `CONSUMER_C` (a consumer that references only the analyzer compiled although the runtime types are missing, or failed
  on something other than a missing runtime type).
- `CONSUMER_D` (the runner wrote no `ApiLite.Validators.g.cs` or `ApiLite.JsonCodecs.g.cs`, or its output differs from
  the in-compiler output) and `CONSUMER_D_SEENMEMBERS` (the same for `ApiLite.SeenMembers.g.cs`);
  `CONSUMER_D_ANALYZER_ABSENT` (the analyzer is not in the compiler's list under `ApiLitePreCompile=true`),
  `CONSUMER_D_STANDDOWN` (a generator wrote a file in the compiler under it, or the runner wrote none),
  `CONSUMER_D_ALIAS` (a spelling of the value that turns the mode on left both the runner and the compiler writing),
  `CONSUMER_D_LATE` (a mode selected late, by a target before `PrepareForBuild`, left the runner's output absent or the
  compiler writing), `CONSUMER_D_ANALYZER_NEEDS_COMPOSER` (the analyzer does not load cleanly without the Composer
  analyzer path).
- The build-property guards (`PRECOMPILE007`, `PRECOMPILE008`; [pre-compile mode](precompile.md)):
  `CONSUMER_D_GLOBALCONFIG`, `CONSUMER_D_GLOBAL_MIXED` and `CONSUMER_D_EXPLICIT_CONFIG` (a `.globalconfig`, or an
  editorconfig file added through `EditorConfigFiles`, that sets `build_property.ApiLitePreCompile` did not fail the
  build with `PRECOMPILE007`), `CONSUMER_D_NO_SDK_CONFIG`, `CONSUMER_D_NO_SDK_CONFIG_PLAIN` and
  `CONSUMER_D_CONFIG_DISABLED` (`GenerateMSBuildEditorConfigFile` other than `true`, with and without pre-compile, did
  not fail with `PRECOMPILE008` alone) and `CONSUMER_D_FLIP_OUTPUT` (switching pre-compile off, or on twice, with the
  output folder inside the project did not build green).
- `CONSUMER_E` (a project that only references a consumer of the package loaded the generator), `CONSUMER_F` (the
  executable's output lacks the Neemle.ApiLite or json.lite runtime, or a build-time dependency reached it) and
  `CONSUMER_G` (with the Composer analyzer path added twice the generator emitted nothing).
- `RUNNER_PROBE`, `RUNNER_DECLARED`, `RUNNER_SDK` and `RUNNER_NEGATIVE` (the packed runner's self-test against the
  declared compiler and against the SDK's, and its refusal with `PRECOMPILE006` when there is no compiler).

For the packed generator assembly, which is read by metadata and never loaded, `ANALYZER_PRESENT` and
`MANIFEST_GENERATOR_PRESENT` say that the analyzer type (`PeerAddedMemberAnalyzer`) or the manifest generator
(`SeenMembersGenerator`) is missing, has lost its attribute, is abstract (the compiler cannot create it), or, for the
analyzer, is registered for no C# (the `[DiagnosticAnalyzer]` languages are read from the attribute); an entry the
reader cannot read (empty, truncated, not an assembly) fails both with `holds no readable metadata`, and never
crashes the run. `GENERATOR_SELF_TEST` says the check did not refuse a planted failure: the self-test plants each one
in a copy of the real assembly (a renamed type or attribute, an analyzer registered for Visual Basic only, an abstract
analyzer or generator, an empty, a cut off and a text entry) and requires the check to refuse it with its own code
and message, and not the other check's.

A peer that cannot be built is reported as `CONSUMER_I_PEER`, as above; no `CONSUMER_NOT_RESTORABLE` code exists.

### Online restore is required

The stages restore from nuget.org. `scripts/PackCheck package` also restores its throwaway consumers into a fresh,
empty package cache on purpose (it checks what a first-time consumer gets), so no cache, `.dev-data/` included, makes a
stage work offline. Run the stages with network access.

### Known advisories

An advisory the stages print and the project has decided to accept is recorded here with the date it is reviewed by.
An entry is removed when the cause is gone, and renewed with a new date, by someone who has looked at it again, when it
is not.

**NU1903, `Microsoft.DotNet.ILCompiler` 10.0.10 (GHSA-p3jp-9v83-76w9).** The restore of `demo/ApiLiteDemo.csproj` in the
integration stage warns that the package has a known high severity vulnerability (the .NET Brotli decoder writes out of
bounds; the advisory covers 10.0.0 up to but not including 10.0.14, the first patched version). The package is in no
project, props or lock file: the demo sets `PublishAot`, so the SDK adds the NativeAOT compiler as an implicit package
at the version its own table names, and the SDK is the one named on the `FROM` line of `docker/test/Dockerfile`
(10.0.302 when this entry was written; the tag now floats within 10.0, and the SDK 10.0.404 it resolves to today
brings 10.0.15, outside the advisory). A probe project restored in that image asks for
`Microsoft.DotNet.ILCompiler.10.0.10` with `PublishAot` on and for nothing of the kind with it off.

- **Exposure.** The compiler is a build-time tool of the demo, used by the test stages in the test container only. The
  demo is not packed into `Neemle.ApiLite`, and nothing of that package reaches a consumer. `Directory.Build.props`
  lists `NU1903` in `WarningsNotAsErrors`, so the strict build does not fail on it.
- **Decision.** Nothing is pinned any more: the exception is for the NuGet package `Microsoft.DotNet.ILCompiler`, which
  the floating SDK adds for the demo's `PublishAot`, and it covers the test stages only. The SDK tag floats within 10.0,
  so a build that has pulled the current SDK restores a patched compiler with no change to any file.
- **Review by 2026-12-19.** By then a build with the floating SDK restores `Microsoft.DotNet.ILCompiler` 10.0.14 or
  later and this entry is removed, or the exception is renewed here with a new date.

### Updating the SDK image

The project never pins an exact version of an image. The SDK is named on the `FROM` line of `docker/test/Dockerfile`
(and, with the same tag, on the build stage of `docker/demo/Dockerfile`) by its major version only,
`mcr.microsoft.com/dotnet/sdk:10.0`: no patch number and no digest. The tag floats within 10.0, so Docker takes the
latest SDK of the series when it builds. The test image built from it is named by `run.sh` ("The test image name"),
which hands the name to `compose.yml`. To take a newer patch:

1. `docker pull mcr.microsoft.com/dotnet/sdk:10.0` (and `docker pull
   mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` for the demo image), then
   `docker image inspect mcr.microsoft.com/dotnet/sdk:10.0 --format '{{json .Config.Env}}'` shows the
   `DOTNET_SDK_VERSION` and `DOTNET_VERSION` it now is.
2. Rebuild: `run.sh` builds `docker/test/Dockerfile` on every run; Docker reuses the cached layers of the earlier SDK
   until the base image changed, which the pull above has done.
3. To move to the next major (11.0), change the tag on the `FROM` line of `docker/test/Dockerfile` and on both `FROM`
   lines of `docker/demo/Dockerfile`; the shell test `apil17-demo-image-policy.sh` fails when the two SDK tags differ,
   or when a `FROM` carries a patch number or a digest.
4. Check that the SDK still satisfies `global.json`, then run `docker/test/run.sh implemented` and commit the change
   together with its result.
