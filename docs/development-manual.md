# Development manual

How to work on Neemle.ApiLite itself: what the host needs, how to build and test, what is where, how a change is proven
and how the package is put together. Using the package in an application is the
[installation manual](installation-manual.md); every setting is in the
[configuration manual](configuration-manual.md).

## What the host needs

Every build and every test runs in Docker through one script. The host needs:

- Docker with Compose, and a rootful daemon without user-namespace remapping (Docker Desktop, or Docker Engine in its
  default mode). `docker/test/run.sh` refuses rootless Docker and `userns-remap`;
- a user that is not root: the script refuses UID 0;
- network access: every stage restores from nuget.org, and no cache makes a stage work offline;
- bash, to start `docker/test/run.sh`.

The host needs no .NET SDK, and nothing is built on the host. The SDK lives in the test image, whose `FROM` line in
`docker/test/Dockerfile` names it, and the build stage of the demo image (`docker/demo/Dockerfile`) names the same tag:
a shell test in stage `unit` fails when the two differ. This manual states no tag, so it cannot disagree with either
file. Every project targets `net10.0`, and `global.json` asks for the .NET 10 SDK and accepts a later feature band.

## Build and test

```
docker/test/run.sh implemented   # stages unit and integration, in that order: run this before a change goes up
docker/test/run.sh unit          # one stage
docker/test/run.sh integration   # one stage
docker/test/run.sh all           # every stage in rulebook order
```

The script takes exactly one argument and has no test filter, no project argument and no option. To run less than a
stage, run the stage that holds the check: the first failure stops the stage, and the stages run in the order below.

What each stage runs (from `docker/test/stage.sh`):

- **`unit`**: the eleven shell tests of `tests/shell` (four of the runner itself, six of the test image tag, the SDK
  report and the logs, one of the demo image's policy), then
  `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror`, every test of `tests/Neemle.ApiLite.UnitTests`, and the
  list of that project's test names.
- **`integration`**: the same strict build, every test of `tests/Neemle.ApiLite.IntegrationTests` and the list of its
  test names, the pre-compile runner's `--self-test`, `dotnet pack` into `artifacts/`, `scripts/PackCheck` (`package`,
  `demo-guard-self-test`, `demo-guard`) and `dotnet run --project demo -c Release -- --check`, whose log must hold the
  line `demo ok`.

Exit statuses of `run.sh`: 0 when every requested stage ran and passed; 1 when a stage failed (it names the stage, and
no later stage starts, in `all` too); 2 for a usage error or a refusal before any container starts (root, rootless
Docker, an output folder that is a symbolic link). Stages 3a, 4 and 5 are recorded as not applicable (no AI-backed
surface, no user interface); `all` runs every other stage, `curl-prod` (6) and `prod` (7) included.
[Testing](testing.md) holds the refusals, the N/A record, the throwaway consumers and the failure codes `PackCheck`
prints.

Where things go (all gitignored except `artifacts/.gitkeep`):

- `.dev-temp/test-results/<stage>/`: one `<step>.log` per step, `unit.trx` or `integration.trx`, and `list-tests.log`.
- `.dev-data/nuget/` and `.dev-data/nuget-http/`: the NuGet package and HTTP caches the containers restore into.
- `artifacts/`: the packed `Neemle.ApiLite.<version>.nupkg` and `artifacts/.demo-packages`, the demo's restore folder.
- `bin/` and `obj/`: build output, in the working tree, written by the container as the calling user.

`list-tests.log` is the names of the tests the stage's xunit project holds. The union of the two logs is the list of
every xunit test; it does not hold the shell tests of `tests/shell` or the checks of `scripts/PackCheck`, which are not
xunit tests. A change that moves tests between the two projects must leave the union unchanged.

The container runs as the calling user, `run.sh` changes nothing on the host except by starting containers, and the
stages empty their own results folder when they start. The stages rebuild `bin/`, `obj/` and `artifacts/` in the
working tree, so do not build on the host in between; run the stage again.

## Repository layout

- `src/Neemle.ApiLite.Generator`: the generators and the analyzer (`ApiGenerator`, `McpToolGenerator`,
  `OpenApiGenerator`, `ValidationGenerator`, `RegistrationGenerator`, `JsonCodecGenerator`, `SeenMembersGenerator`,
  `PeerAddedMemberAnalyzer`), and `AnalyzerReleases.Unshipped.md`, the source of the diagnostics table.
- `src/Neemle.ApiLite.Runtime`: the attributes and the runtime the generated code calls. `ApiLiteBindings` of the
  generator names the default types.
- `src/Neemle.ApiLite.Runner`: the pre-compile runner, an executable that runs the generators before the compiler.
- `src/Neemle.ApiLite`: the package project. It packs the three assemblies and `assets/Neemle.ApiLite.props` and
  `.targets` (as `buildTransitive/`), and holds the target that cleans the pack output.
- `src/Packaging.props`: the package metadata and `PackageOutputPath` (`artifacts/`).
- `src/PackageReadme`: the short README that ships inside the package. The repository `README.md` is the contributor
  page.
- `tests/Neemle.ApiLite.UnitTests`: generator output read as source and diagnostics, and runtime and runner classes
  called directly.
- `tests/Neemle.ApiLite.IntegrationTests`: tests that compile generated code, load it and run it through ASP.NET and
  MCP, and tests that start `dotnet` subprocesses.
- `tests/Neemle.ApiLite.TestSupport`: the harness both share. It holds no test.
- `tests/Neemle.ApiLite.Tests`: holds `EmissionRegister.txt` only. A test names that path, so it stays.
- `tests/PackConsumer`: the sources of the throwaway consumers `scripts/PackCheck` builds.
- `tests/shell`: shell tests of `run.sh` and `stage.sh`, and the demo image's policy test, run first by stage `unit`.
- `scripts/PackCheck`: the package and demo checks, a project run with `dotnet run --project scripts/PackCheck`.
- `scripts/NupkgTool.cs`: a file-based tool with `entries`, `show` and `compare` over a `.nupkg`.
- `demo`: an inventory service that uses only the packed package.
- `docker/test`: `run.sh`, `stage.sh`, `output-dirs.sh`, the `Dockerfile` and `compose.yml`.
- `nuget-local` and `nuget.config`: the local feed and the sources of the repository (see the
  [installation manual](installation-manual.md#the-nuget-local-feed)).
- `Directory.Build.props`: settings shared by every project, among them the version of the package and of its three
  dependencies.
- `docs`: these pages. `CHANGELOG.md` and `REVIEW-NOTES.md` sit at the root.

## The test projects

There are two test projects, `Neemle.ApiLite.UnitTests` and `Neemle.ApiLite.IntegrationTests`, and a support project,
`Neemle.ApiLite.TestSupport`, that both use and that holds no test. A new test goes where its dependency is:

- a test that reads generator output as source text or diagnostics, or calls a runtime or runner class directly, goes in
  `Neemle.ApiLite.UnitTests`;
- a test that compiles generated code and runs it, drives the ASP.NET or MCP pipeline, or starts a real `dotnet`
  process, goes in `Neemle.ApiLite.IntegrationTests`;
- a helper two test projects need goes in `Neemle.ApiLite.TestSupport`.

All three projects use the namespace `Neemle.ApiLite.Tests`. `TestSupport` keeps the assembly file name
`Neemle.ApiLite.Tests.dll` because the harness adds that file to the references of the sources it compiles and the
product grants its internals to that name. `Neemle.ApiLite.Runtime` and `Neemle.ApiLite.Generator` grant their
internals to the two test assemblies and to the harness assembly, and `TestSupport` grants its own to the two test
projects (each `AssemblyInfo.cs`).

A test that starts a nested process (the package-cleanup tests run `dotnet msbuild`) gives it
`APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS` seconds, a whole number from 1 to 900 with a default of 180. `compose.yml`
forwards the variable from the caller's environment into the container. The harness stops the whole process group on a
timeout and does not retry.

Checks read the documentation, so a docs change can fail a stage. `DocsAgreementTests` (unit) requires every row of
`AnalyzerReleases.Unshipped.md` to have a row of `docs/diagnostics.md` with the same id, severity and text, the "are
warnings" sentence to list exactly the warning rows, and every relative link of `README.md` and `docs/*.md` to resolve
to a file and, where it names one, a heading. `ModelDeclarationDocsTests` (unit) requires that only the migration page
uses the words of the former access surface, that the migration page names every removed symbol and quotes only lines of
the files it names, that its worked hosts and the sample of the README build and generate with no error and no `APILITE`
diagnostic, that the page of diagnostics has a row for each id of the model declarations that agrees with the release
row and the descriptor, and that every path in a code span of a Markdown page of the README, `docs/` and `demo/` that
starts with `src/`, `tests/`, `docs/`, `demo/`, `scripts/` or `docker/` (with an optional line range) exists.

## Proving a change: the mutant

The repository has no mutation-testing tool, so a mutant is made by hand and the stages are the judge. The practice, in
order:

1. State what the change must do and name the stage that would notice if it did not: a generator or runtime change is
   seen by `unit` or `integration`, a package-layout or build-target change by `integration` (`dotnet pack`,
   `PackCheck package`, the demo check).
2. Break the thing on purpose in the working tree: remove the target, flip the condition, drop the emitted line. Run
   that stage and expect it red, with the failure naming the broken thing. A mutant that leaves the stage green shows a
   check that guards nothing.
3. Put the real change back, run the stage again and expect it green, then run `docker/test/run.sh implemented`.
4. Never commit the mutant. The stages write into the working tree, so revert it before the next run.

Because the script has no filter, a mutant costs a whole stage; choose the cheaper stage that must see it.

## Adding a diagnostic, a property or a page

- **A diagnostic.** Add its row to `src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md` and the same row to the
  table of [diagnostics](diagnostics.md), and add its id to the "are warnings" sentence when it is a warning.
  `DocsAgreementTests` fails on any disagreement.
- **A build property the generators read.** Add it to `ApiLiteBindings`, to `CompilerVisibleProperty` in
  `src/Neemle.ApiLite/assets/Neemle.ApiLite.props`, and, if the pre-compile runner must see it, to the
  `_ApiLiteOption` list of `Neemle.ApiLite.targets`. Document it in [build properties](build-properties.md) and in the
  [configuration manual](configuration-manual.md).
- **A page.** Link it from `README.md` and `docs/README.md`; a relative link that does not resolve fails
  `DocsAgreementTests`.

## The package

`dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1` is run by stage `integration`. It
writes one package, `Neemle.ApiLite.<ApiLiteVersion>.nupkg`, with these entries:

- `analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll`: the generators and the analyzer, the only entry under
  `analyzers/`;
- `lib/net10.0/Neemle.ApiLite.Runtime.dll`: the runtime;
- `buildTransitive/Neemle.ApiLite.props` and `.targets`: the build properties and targets of the package;
- `tools/runner/`: the pre-compile runner assembly and its `runtimeconfig.json`, and nothing else;
- `README.md` and `LICENSE`.

It declares `Neemle.CSharpComposer` and `Microsoft.CodeAnalysis.CSharp` (both compile assets only), `Neemle.JsonLite`
(all assets) and a framework reference to `Microsoft.AspNetCore.App`. It carries no copy of any dependency:
`PackCheck package` fails on any other assembly, any other dependency, and a declared version that differs from
`ApiLiteComposerVersion`, `ApiLiteRoslynVersion` or `ApiLiteJsonLiteVersion` in `Directory.Build.props`. Each of the
three properties is the minimum version of a plain `PackageReference` (no brackets, no floating range), and the nuspec
states it as a minimum, a lower bound NuGet resolves from; `PackCheck` compares that lower bound with the property.

`ApiLiteCleanPackageOutput`, a target of `src/Neemle.ApiLite/Neemle.ApiLite.csproj` that runs before `GenerateNuspec`,
deletes this package's earlier packages from the top of the pack output folder, so that, in the normal case, the
folder holds one `Neemle.ApiLite` package after a pack. A file goes only when its name is
`Neemle.ApiLite.<version>.nupkg` or `.snupkg` with a version starting with a digit and its nuspec names the id
`Neemle.ApiLite`. Nothing is deleted when the output folder is empty, missing, a filesystem root, a symbolic link or
the project's own folder, and in those cases the guarantee of one package does not hold. `.gitkeep`,
`.demo-packages` and other packages stay.

The deletion runs before the new package is written, so a pack that fails after that point leaves the folder without
the earlier packages and without a new one. Run the pack again; `PackCheck package` stops with `ONE_PACKAGE` unless the
folder holds exactly one `.nupkg` file and it is a `Neemle.ApiLite` package.

## The demo

`demo` is a small service that references the packed package from `artifacts/` and nothing else of the repository. Its
project sets `PublishAot=true`, which states the NativeAOT claim of the package, and stages 6 and 7 verify it: they
publish the demo as a fully static NativeAOT executable for musl (`docker/demo/Dockerfile`, with zero publish warnings,
see [demo-image.md](demo-image.md)) and run the stage-3 curl suite against it, the same suite that stage 3 runs against
the JIT build. Stage `integration` runs the demo with `dotnet run --project demo -c Release -- --check`, that is on the
ordinary runtime: it starts the server on a free loopback port, calls it over HTTP, prints one line per chapter and
ends with `demo ok`. So `--check` proves that the packed package works end to end in a consuming project, and the
NativeAOT claim is proven by the later stages, not by `--check`. `PackCheck demo-guard` fails
when the demo references a project of the repository or does not consume the package, and `demo-guard-self-test` plants
each way around that and requires the guard to refuse it. The chapters are in the [demo README](../demo/README.md).

## Dependencies

The generators write C# through `Neemle.CSharpComposer` and read the C# compiler through
`Microsoft.CodeAnalysis.CSharp`; the JSON codecs come from the embedded json.lite emitter. The versions of all three
are properties in `Directory.Build.props`. The repository restores `Neemle.JsonLite` from its `nuget-local` folder
(`nuget.config` maps the id to it), and `PackCheck` requires it to pin the same Composer as this repository. Adding
or changing a dependency changes what the package declares, which `PackCheck package` compares with the properties.

## Continuous integration

`.github/workflows/ci.yml` runs on every push to `main` and on every pull request. It has one job per stage that runs
there (`unit`, `integration`, `curl-dev`, `curl-prod`, `prod`; each after `unit` `needs` the one before), in the order
of the stages in [Testing](testing.md#ci), three security jobs, `8 sast`, `9 leak` and `10 dast`, described below, and
one job that is not a stage, `quick build and pack`:

- **`quick build and pack`** runs the strict build and the pack of the package without Docker, with `setup-dotnet`, on
  the shared self-hosted runners, or on `ubuntu-latest` for a pull request from a fork (15 minutes at most). It neither
  `needs` a job nor is needed by one; a newer run of the same pull request cancels it, and a push run is never cancelled;
- **`1 unit`** runs `docker/test/run.sh unit` on an `ubuntu-latest` runner (30 minutes at most);
- **`2 integration`** runs `docker/test/run.sh integration` the same way (45 minutes at most), and `needs` the first
  job, so a failing `1 unit` skips it.

Each stage job checks out the repository and runs that one command; `6 curl-prod` then runs two NativeAOT probes of the
validation rules, `tests/AotValidationProbe` and `tests/AotPatternProbe`, and one of what needs OpenSSL,
`tests/AotOpenSslProbe`, with docker only. No stage job installs a .NET SDK or runs a `dotnet` command on the runner. Every stage runs in the test image, as it does on a developer's machine.

The image tag depends on `CI`. When `CI` is exactly `true`, which GitHub Actions sets, `run.sh` names the test image
`apilite-test:local`. Anywhere else the tag is made per worktree, so that worktrees do not share an image; see
[The test image name](testing.md#the-test-image-name). The base image floats on its major version, so a run can resolve
to a newer SDK patch than the one before. The SDK report is the first output of each stage: `run.sh` runs
`stage.sh sdk <stage>`, which prints the resolved `dotnet --version` and `dotnet --list-runtimes` and keeps them in
`.dev-temp/test-results/<stage>/sdk-info.log` ([The SDK each run used](testing.md#the-sdk-each-run-used)). A
workflow has no separate step for it.

The jobs `3 curl-dev`, `6 curl-prod` and `7 prod` run the stages of the same names after `2 integration`; the coverage
gate runs inside `unit` and `integration`. The job names are `1 unit` and `2 integration` for the first two, so the
owner has to rename the required status checks of the `main` branch protection to match.

The security jobs run the stages `sast` (`8 sast`, after `1 unit`), `leak` (`9 leak`, after `3 curl-dev`) and `dast`
(`10 dast`, after `6 curl-prod`), each through `docker/test/run.sh <stage>` like the others, and keep their reports as a
workflow artifact (`sast-evidence`, `leak-evidence`, `dast-evidence`) whether they pass or not. They fail at a finding at
the severity floor (a CodeQL result of level error, a ZAP alert of risk High, a leak verdict FAIL) and at a gate that did not
prove itself; what they scan, what they leave out and why is in [Testing](testing.md#security-stages). The owner has to add
the three job names to the required status checks of `main` when they should block a merge.

Status on 2026-12-10: the workflow runs on GitHub again (the block on the Actions billing of 2026-12-06 is lifted: a run
of the pull request of APIL-95 on 2026-12-10 finished green in all five jobs). The first run of each security job is on the
pull request of APIL-189; a result of a stage on GitHub is the run's own, a local run of the same stage is another.
