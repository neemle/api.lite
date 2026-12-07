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
`.Runner`; `Neemle.ApiLite` is the package project and compiles no source).

Nothing is left out of that measurement by design. What coverlet 10.1.1 leaves out, as observed in a real stage with
the settings of this repository: a class or a method that carries `[ExcludeFromCodeCoverage]` or `[ExcludeFromCoverage]`
(the second matched by name, in any namespace), a whole assembly that carries `[assembly: ExcludeFromCodeCoverage]`, and
what the settings exclude (by assembly, file or attribute, or by an `Include` that narrows the set). Hand-written
`[GeneratedCode]`, `[CompilerGenerated]` and `[Obsolete]` stayed in the report, class and method alike: they leave
nothing out. A report read alone cannot tell what was left out, so the gate would pass a smaller measured set.
`scripts/CoverageGate -- guard` fails the stage, in every mode (step `coverage-exclusion-guard`), when

- a `.cs` file of `src` holds `ExcludeFromCodeCoverage`, `ExcludeFromCoverage`, `GeneratedCode` or `CompilerGenerated`
  as code (a comment, a string or a longer identifier such as `GeneratedCodeAnalysisFlags` is not code). The first two
  drop code. The last two are tripwires and nothing more: coverlet 10.1.1 was not observed to drop anything for them,
  but hand-written use of either is an anomaly in this library and a collector upgrade could start honouring them (the
  lock file pins the version, so the flag is a cheap alarm). `[Obsolete]` is not flagged: it changes nothing in the
  report, and a deprecation in the public API must not turn every stage red;
- a `.runsettings`, `.csproj`, `.props` or `.targets` file of the repository holds an `Exclude`, `ExcludeByFile` or
  `ExcludeByAttribute` element, or an `Include` or `Update` attribute that names one of those four words
  (`<AssemblyAttribute Include="...ExcludeFromCodeCoverage" />`, `<Using Include="...ExcludeFromCodeCoverageAttribute"
  Alias="X" />`);
- a folder below `src` (each is a project) holds a `.cs` file and is not one of the three shipped assemblies
  (`src/<P>: compiles source, not gated`): a fourth assembly with code, or a first source file in `Neemle.ApiLite`,
  would otherwise ship ungated, outside the `Include` of `tests/coverage.runsettings` and unseen by the guard. The
  list is `Gate.Shipped`, read by the gate and by the guard; the runsettings `Include` names the same three, and
  nothing checks that yet (see the limits below);
- a symbolic link to a folder lies under the walked tree (`symlink not followed`): the guard does not follow it, so it
  cannot read what it holds.

The SDK default globs exclude `bin/**` and `obj/**` relative to the project folder only, so a `bin` or `obj` that is a
direct child of a project is not compiled, and one nested deeper (`src/<P>/Sub/bin`) is. The walk skips `bin` and `obj`
at any depth, so a nested one, which is compiled, is not judged (a stated limit below). It skips `.git`, `.dev-data`,
`.dev-temp` and `artifacts` only as direct children of the repository root; a folder of such a name anywhere else is
read. The allow-list `ExclusionGuard.Allowed` holds the waivers, each a `<path>: <finding>` entry and a rulebook section
5.3.3 waiver; it is empty.

The guard is a tripwire, not a boundary. Limits, stated and not closed: an `Include` filter that narrows a namespace of
an assembly is not seen (one that drops an assembly shows as an absent assembly in the gate); `SkipAutoProps` set to
`true` and any other filter element of `tests/coverage.runsettings` are not seen; a name reached through an MSBuild
property or item metadata (`Include="$(X)"`) is not seen; a `.cs` file outside `src` is not read; an attribute name
spelled with a unicode escape in C# (`\u0045xclude...`) is not a word to the lexer; a `bin` or `obj` folder nested below
a project folder (`src/<P>/Sub/bin`) is compiled but skipped by the walk, so an excluded class in it is not seen; a
`.cs` file directly under `src`, outside any project folder, is not judged; non-`.cs` source (`.fs`, `.vb`) in an
ungated project is not judged; `.projitems` and any settings-file extension other than the four read are not scanned; a
nested project inside a shipped folder is not told from the folder it lies in (the guard keys on folders, not on
`.csproj`); the `Include` or `Update` word scan flags a file or package whose name contains a guarded word (`Compile
Include="Foo/ExcludeFromCodeCoverage.cs"`; waivable through `ExclusionGuard.Allowed`, none on the real tree); a dangling
`.cs` symbolic link makes the guard print a stack trace instead of a finding (the stage still ends red); and the
`Include` of `tests/coverage.runsettings` is not compared with `Gate.Shipped` (a later leaf). A follow-up (the coverage
settings read as data: `Include` equal to `Gate.Shipped`, `SkipAutoProps` not `true`, no filter element besides them;
and the escape spelling in the lexer) is named and pending: none of it is done.

`scripts/CoverageGate` (a project, like `PackCheck`) reads the Cobertura files of a stage and prints lines, branches and
methods per shipped assembly. A line is one source line of a file, covered when any method on it ran; a branch is one
condition of one jump of one method on one line, so the branches of two methods that share a source line are counted for
each (a half-covered branch cannot hide behind a covered one of the other method); a method is one class, name and
signature, covered when any of its lines ran; the same item in two files counts once, with the larger hit count. Shares
print with the digits it takes not to read 100% (29999 of 30000 is 99.997%). `report` prints the table and exits 0: the
stage runs it by default, so the baseline is visible in `<stage>/coverage.log` and no stage fails on it. `enforce`
prints the same table and exits 1 below 100% of any of the three, for an assembly with no data at all, and for one that
holds no line or no method (0 of 0 is not 100%); set `APILITE_COVERAGE_MODE=enforce` for a run.

What "100%" means here: 100% of the branch conditions that carry a line element in the Cobertura file (5207 in each
stage today, summed over the three assemblies). coverlet's own header and the branch rate of two Generator classes count
6 more conditions that no line element carries: 4 in `JsonCodecGenerator.<StructuredRoots>d__14` and 2 in
`McpSchemaWalk` (header 5213 against 5207 in the unit stage; 2 of the 6 are not hit in the integration stage). The gate
does not read them, so a stage can read 100% in the gate and below 100% in coverlet's header. The cause inside coverlet
is not identified. Until a follow-up decides how those conditions are gated (on class branch rate too, or a recorded
waiver), the gate's 100% is not a reason to flip `APILITE_COVERAGE_MODE` to `enforce` by default.

`selftest` writes Cobertura files of its own and checks that `enforce` accepts a complete one and, for each of the three
assemblies, written out in the self-test and not read from the gate's own list, refuses each planted gap naming it and
its share: an uncovered line, branch or method, a second method that is not run, a branch shared by two methods on one
line, a package with no class, and 29999 of 30000 lines, branches and methods; it also refuses each assembly absent and
a report with nothing. It then plants every guard rule above (each exclusion form, a project that compiles source and is
not shipped, the folders the walk skips and reads, the `Include` and `Update` attributes, a symlinked folder), the forms
that are not exclusions and the allow-list into trees of its own and checks the guard judges each. Each stage runs it
first (`coverage-gate-self-test.log`), then prints the table (`coverage.log`), then runs the guard last
(`coverage-exclusion-guard.log`), so a red guard still leaves the table in the log and on the console; the stage ends
red.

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
