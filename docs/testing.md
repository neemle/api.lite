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
   `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror` and every test of `tests/Neemle.ApiLite.UnitTests`, then
   the coverage gate (see Coverage): the stage fails below 100% of lines, branches or methods of any shipped assembly.
   Implemented.
- **2, `integration`**: the same strict build, every test of `tests/Neemle.ApiLite.IntegrationTests` (which includes
   the unit project's tests, see below), the same coverage gate, the pre-compile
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
  `dotnet` subprocesses (the package-cleanup tests). Its project also compiles every source file of
  `Neemle.ApiLite.UnitTests` (`<Compile Include>` with `LinkBase="UnitTests"`; the files are linked, not copied) and the
  `bindings.*.fixture` embedded resources, so the integration stage runs the unit stage's tests too (the test count of
  the integration stage is the sum of both projects') and reaches the coverage gate on its own, under its own
  collector, without help from the unit stage's run. The unit project's `Neemle.ApiLite.Runner` tests run in-process
  (the runner's `InternalsVisibleTo` names the integration assembly as well), which is how the runner is measured in
  this stage: no subprocess collector. Both projects use the namespace `Neemle.ApiLite.Tests`, so a type name must not
  occur in both.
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

## N/A record

- **Stages 4 and 5 (UI):** not applicable. The repository ships a library and a console demo with no user interface:
  nothing renders in a browser, so there is no UI to test. If a UI is ever added, these stages stop being N/A.
- **Stage 3a (AI eval):** not applicable. Nothing in the repository is an AI/LLM-backed surface in the sense of §701.7:
  the library generates MCP tool wrappers and schemas for a host, but contains no model call, prompt or model output it
  depends on. A change that adds such a surface makes stage 3a mandatory, after `integration` and before `curl-dev`.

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

`.dev-data/` and `.dev-temp/` are gitignored.

## Coverage

The unit and the integration stage each run their own test project with `coverlet.collector` (`--collect "XPlat Code
Coverage" --settings tests/coverage.runsettings`) and write Cobertura (`coverage.cobertura.xml`, under a folder per run)
next to the TRX in `.dev-temp/test-results/<stage>/`. The collector is a test-project-only reference (MIT, no
dependencies, `PrivateAssets=all`) of `Neemle.ApiLite.UnitTests` and `Neemle.ApiLite.IntegrationTests`; `src` never
references it. It measures the three shipped assemblies with code (`Neemle.ApiLite.Generator`, `.Runtime` and
`.Runner`; `Neemle.ApiLite` is the package project and compiles no source) and nothing else; only compiler-generated
code is left out (coverlet's defaults: the `Obsolete`, `GeneratedCode` and `CompilerGenerated` attributes), and any
`[ExcludeFromCodeCoverage]` in `src` is a waiver of its own.

Each stage is measured on its own and must reach 100% of lines, branches and methods of each of the three assemblies
by itself: the integration stage does not add to the unit stage. That is why the integration project compiles the unit
project's test sources (see the projects above): the same tests, run again under the integration collector, cover the
Generator, the Runtime and, in-process, the Runner. A test that is removed or weakened turns both stages red at the
coverage step.

`scripts/CoverageGate.cs` reads the Cobertura files of a stage and prints lines, branches and methods per shipped
assembly (a line, a branch condition and a method counted once however many files hold it), as `hit/valid percent`:

```
  Neemle.ApiLite.Generator     lines 4805/4805 100%      branches 3500/3500 100%      methods 636/636 100%
```

Read the three figures of one row separately: a line with two branches counts once as a line and twice as branches, so
an assembly at 100% of lines can still miss a branch (the `gaps` step names the class, file, line and branch). The gate
has two modes and a self-test:

- `enforce` prints the table and exits 1 below 100% of any of the three measures of any of the three assemblies, or for
  an assembly with no data at all (each failing figure is printed as a
  `GATE <assembly>: <measure> <hit>/<valid> (<percent>)` line,
  then `FAIL coverage gate: <count>`; a pass ends with `PASS coverage gate: 100% everywhere`). **This is what a stage
  runs by default**: `docker/test/run.sh unit`, `integration` and `implemented` fail at the `coverage` step (exit 1,
  `coverage.log`) when any assembly is below 100% in either stage, and a later stage then does not run.
- `report` prints the same table and exits 0. Set `APILITE_COVERAGE_MODE=report` (it reaches the container through
  `compose.yml`) while iterating, for example together with `APILITE_TEST_FILTER`; a run like that is never a stage
  verdict.

`scripts/CoverageGaps.cs` is the work list, never a verdict: it prints, per class, the uncovered methods, the uncovered
lines (each named by its file, so a covered line 5 of one part of a partial class does not hide an uncovered line 5 of
another) and the lines with a branch that is not taken, which is what the next test has to reach. A stage runs it
before `enforce`, so the list is in `coverage-gaps.log` and on the console when the gate fails; its own `selftest`
(a partial class whose two files share a line number) runs first, as `coverage-gaps-self-test`.

`selftest` writes Cobertura files of its own, one complete and, for each of the three assemblies in turn, one for each
planted gap (an uncovered line, branch or method, the assembly absent), plus a method that is not run and no report at
all, and checks that `enforce` accepts the complete one and refuses every gap naming it; each stage runs it first
(`coverage-gate-self-test.log`), so a gate that cannot fail, or looks at one assembly only, fails the stage before the
real figures are read.

A red gate ends the stage at the `coverage` step (its log is `coverage.log`), so the steps after it do not run: the
`list-tests` log and, in the integration stage, the runner self-test, pack, PackCheck and the demo.
`APILITE_TEST_FILTER` takes a `dotnet test --filter` expression for the unit stage's test step while a leaf is iterated
(for example `FullyQualifiedName~Runtime`); the coverage of such a run is that of the selected tests only, so it needs
`APILITE_COVERAGE_MODE=report`, and a stage verdict is only ever a run without either variable.

The test projects restore from a committed `packages.lock.json` each (`RestorePackagesWithLockFile`), so the content
hash of every package they use is pinned; on CI (`ApiLiteOnCi`) the restore is locked and any drift fails. The `src`
projects are not locked. A change of a dependency version changes the lock files in the same commit.

## How it runs

`docker/test/run.sh` builds `docker/test/Dockerfile` (the .NET SDK image, pinned by digest) under the name
`apilite-test:local`, then starts the stages' containers with `docker/test/compose.yml`. The repository is mounted
read-write at `/src`. The container runs as the calling user's UID:GID, so every file it writes into the repository
belongs to that user. `run.sh` takes the UID from bash's own read-only `EUID` and refuses root; it refuses a group id
from `id -g` that is not a plain number, and `stage.sh` refuses root inside the container the same way. `HOME` and
`DOTNET_CLI_HOME` are a folder inside the container that any UID can write, so nothing the SDK keeps for itself lands
in the repository.

`run.sh` changes nothing in the repository on the host: it validates, then only starts containers and reads their exit
statuses. Deleting earlier results, creating the output folders (`.dev-temp/test-results/<stage>`, the two NuGet
caches, `artifacts/.demo-packages`) and writing every log happen inside a test container, through
`docker/test/stage.sh` (`clean`, `prepare`, `log` and `run`). This matters for symbolic links. `run.sh` refuses an
output folder that is a link before any container starts, and `stage.sh` checks the same folders again right before it
changes anything. A link swapped in after a check is resolved inside the container, whose only view of the host is the
repository mounted at `/src`, so no deletion or write can reach a host path outside the repository. A check on the host
followed by a deletion on the host could not promise that: the path could change between the two.

Inside the container `stage.sh run` runs the stage's steps under `set -euo pipefail`; each step's output goes through
`tee` into its log, and the step's own status decides. The shell tests' output is written by a second container
(`stage.sh log`) that reads it from a pipe.

Builds happen only in the container (§601.2): every stage rebuilds `bin/`, `obj/` and `artifacts/` in the working tree
from inside its container, restoring into `.dev-data/`. Do not build on the host between runs; run the stage again
instead.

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
- `apil13-stage-boundary.sh`, as container user 1000:1000: the container side. With `.dev-temp`,
  `.dev-temp/test-results` or the unit results folder a link to an outside folder, `stage.sh` `clean`, `prepare`,
  `log` and `run` must each refuse with exit 2 and touch nothing outside; with real folders, `prepare`, `log` and
  `clean` must do their job.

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
at the version its own table names, and the SDK is the one pinned on the `FROM` line of `docker/test/Dockerfile`
(10.0.302). A probe project restored in that image asks for `Microsoft.DotNet.ILCompiler.10.0.10` with `PublishAot` on
and for nothing of the kind with it off.

- **Exposure.** The compiler is a build-time tool of the demo, used by the test stages in the test container only. The
  demo is not packed into `Neemle.ApiLite`, and nothing of that package reaches a consumer. `Directory.Build.props`
  lists `NU1903` in `WarningsNotAsErrors`, so the strict build does not fail on it.
- **Decision.** Accepted for the test stages, with no change to the SDK pin: moving the digest needs a network pull and
  a full run of both stages (the steps below), which is a separate decision.
- **Review by 2026-12-19.** By then the SDK pin is moved to an image whose runtime is 10.0.14 or later and this entry
  is removed, or the exception is renewed here with a new date.

### Updating the SDK image

The SDK is named in one place, the `FROM` line of `docker/test/Dockerfile`, as
`mcr.microsoft.com/dotnet/sdk:<tag>@sha256:<digest>`. Docker uses the digest, which is the digest of the multi-arch
manifest list, so the same image is used on amd64 and arm64 hosts. The test image built from it is always called
`apilite-test:local`: `run.sh` holds that name and hands it to `compose.yml`, so it does not change with the SDK. To
move to a newer SDK:

1. `docker pull mcr.microsoft.com/dotnet/sdk:<new tag>`
2. `docker image inspect mcr.microsoft.com/dotnet/sdk:<new tag> --format '{{json .RepoDigests}}'` and take the
   `sha256:` value (`docker buildx imagetools inspect mcr.microsoft.com/dotnet/sdk:<new tag>` shows the same digest
   with `MediaType` a manifest list, which confirms it is the multi-arch one).
3. Put the tag and the digest on the `FROM` line of `docker/test/Dockerfile`. Nothing else names the SDK.
4. Check that the new SDK still satisfies `global.json`, then run `docker/test/run.sh implemented` and commit the change
   together with its result.
