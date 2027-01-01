# Testing

Every test stage runs in Docker through one script; the host needs Docker (with Compose) and nothing else, not even a
.NET SDK.

```
docker/test/run.sh implemented   # stages 1, 2 and 3: what a contributor runs before a change goes up
docker/test/run.sh all           # every stage in rulebook order, 1 to 7
docker/test/run.sh unit          # one stage
docker/test/run.sh sast          # the security stages 8, 9 and 10 (sast, leak, dast) run on their own, see Security stages
```

## Stages

The stages run in the order below and the first failure stops the run: a later stage never starts after one failed.

- **1, `unit`**: the runner's own shell tests (`tests/shell`, see below), then
   `dotnet build Neemle.ApiLite.slnx -c Release -warnaserror` and every test of `tests/Neemle.ApiLite.UnitTests`, then
   the coverage gate (see Coverage): the stage fails below 100% of lines, branches or methods of any shipped assembly.
   Implemented.
- **2, `integration`**: the same strict build, every test of `tests/Neemle.ApiLite.IntegrationTests`, then every test
   of `tests/Neemle.ApiLite.UnitTests` again, in a process of its own (see Coverage), the same coverage gate, the
   pre-compile runner's `--self-test`,
   `dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1`, `scripts/PackCheck` with
   `package artifacts`, `demo-guard-self-test` and `demo-guard`, then `dotnet run --project demo -c Release -- --check`,
   whose output must hold the line `demo ok`, then the same for the phone validator demo,
   `dotnet run --project demo-phone -c Release -- --check` (step `demo-phone-check`). Implemented.
- **3a, AI eval**: N/A, see below.
- **3, `curl-dev`**: the curl suite against the dev/runtime build of the demo, in the test container: the
   self-tests of the harness and of its coverage check, `dotnet pack`, `dotnet build demo -c Release`, then the suite
   starts the demo on `127.0.0.1:5088`, drives every route with `curl` and checks that every route of the demo has
   passing cases (see [The curl suite](#the-curl-suite)). Implemented.
- **4, Base UI** and **5, UI**: N/A, see below.
- **6, `curl-prod`**: the stage-3 curl suite, unchanged, against the production image (`docker/demo/Dockerfile`: the
   demo published as a fully static NativeAOT musl executable in a `FROM scratch` image, see [demo-image.md](demo-image.md)),
   built and run by `run.sh` on the host's Docker; the suite runs in a test container on the demo container's network
   (`docker/test/curl/run-remote.sh`, which starts nothing). After the suite the stock clients of
   `docker/test/clients` run against the same image, see [Stock clients](#stock-clients). Implemented.
- **7, `prod`**: the same suite against the root `docker-compose.yml` stack (`docker compose up --build`, a project and
   a free host port of its own), after checking the read-only file system, the dropped capabilities and the loopback
   publish the compose file adds. Both stages log the image they ran (`image-info.log`: its id, which names the exact
   binary, its platform, user, entrypoint, declared health test, size and the files of the container; the image has no
   separate runtime, and the SDK that built it is not recorded in it), fail when the container holds a file but the
   binary, and run the health test the image declares, which must be `./ApiLiteDemo --health` in exec form, first. Implemented; they are not part of `implemented` (they build images).
- **8, `sast`**: CodeQL over the first-party C# (pinned bundle, planted-source self-check, scope floor, severity floor), see
  [Security stages](#security-stages). Implemented; not part of `implemented` or `all`.
- **9, `leak`**: the dev/runtime build of the demo under a fixed load with `dotnet-counters` reading the managed heap after
  each round, see [Leak profile](#leak-profile). Implemented; not part of `implemented` or `all`.
- **10, `dast`**: the production image of the demo attacked with OWASP ZAP from an image pinned by digest, see
  [DAST](#dast). Implemented; not part of `implemented` or `all`.

The tests are three projects under `tests/` (APIL-24):

- `Neemle.ApiLite.UnitTests`: the generators' output read as source and diagnostics, and the runtime and runner classes
  called directly.
- `Neemle.ApiLite.IntegrationTests`: tests that compile the generated code, load it and run it through the ASP.NET and
  MCP pipeline (the endpoint runtime harness, the generated binders, the MCP serving), and the ones that start real
  `dotnet` subprocesses (the package-cleanup tests). The unit project's `Neemle.ApiLite.Runner` tests run in-process,
  which is how the runner is measured in either stage: no subprocess collector. Both projects use the namespace
  `Neemle.ApiLite.Tests`, so a type name must not occur in both.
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

`implemented` runs `unit`, `integration` then `curl-dev`. `all` runs them too, with 3a listed as N/A between
`integration` and `curl-dev`, then lists 4 and 5 as N/A, then runs `curl-prod` and `prod`. The security stages `sast`,
`leak` and `dast` are neither in `implemented` nor in `all`.

### Exit status

| Status | Meaning |
| --- | --- |
| 0 | every requested stage ran and passed |
| 1 | a stage failed; the failing stage and its own exit status are printed, and no later stage ran |
| 2 | usage error, or refused before any container starts (the list follows the table) |

Status 2 refusals: run as root; a group id that is not a number; `docker` not on `PATH` or `docker info` unreadable;
rootless Docker or user-namespace remapping; an output folder (`.dev-temp`, `.dev-data`, `artifacts` and the folders
the stages make in them) that is a symbolic link or not a folder. When the container finds such a folder after the run
has started, that stage fails (status 1) with the same message.

## The curl suite

Stage 3 (`docker/test/run.sh curl-dev`, §702.2, §701.4) tests the demo over real HTTP with `curl`, nothing else in
between. Inside the test container `docker/test/stage.sh` runs four steps and the stage stops at the first failure:

1. `self-test`: `docker/test/curl/self-test.sh` runs the self-tests and the guards to the end and fails if any failed,
   or if one left a file behind in its own `TMPDIR`. The harness self-tests (`harness-selftest.sh` for cases,
   `run_cases` and the store check; `plumbing-selftest.sh` for the demo process, the JSON walk, the tool
   classification and the files; `round4-selftest.sh` for the headers of the final response, the life of a case
   (open, closed, a run error or a failure in a subshell, a state or a journal that cannot be read, a failure before
   `begin`), an answer with a NUL byte and the temp folders; all with the fake
   `curl` and the fake `/proc` of `selftest-lib.sh`) plant every way the harness could be fooled into a green run,
   and the coverage self-test (`coverage-selftest.sh`) plants every failure the coverage check exists to find, and
   the cyclomatic self-test (`cyclomatic-selftest.sh`, with the counter `cyclomatic.awk`) fails when a function of an
   awk walker has a cyclomatic figure over 10 (1 + if, else if, while, for, ?:). A plant must be refused with its
   own message, the case plants marked "one" must fail for that reason only, a coverage plant must make exactly
   the number of problems it states, a plant whose own command failed counts as a failure, and every plant has a
   control that must pass. `guards/` holds the regression guards of section 803 (the reviewer's eleven
   artifacts of round 4, `a01` to `a11`, and the nine blocks of round 6 in `r6-reviewer-blocks.sh`, run by
   `guards/run-guards.sh`): each plants one weakness in the real harness files and requires it to be refused; they are
   never weakened or deleted, the harness is fixed instead. The blocks of round 6 that make a journal unreadable need
   a user who is not root, which the stage is (`run.sh` refuses root).
   The step prints the `awk` of the image: `/usr/bin/awk` is mawk 1.3.4 20240123 (the .NET SDK 10.0 image); the
   walkers and the lexers use no extension of gawk, and the probes of the JSON key spelling (`a01`) and of the C#
   `MapGet` (`a04`) depend on that awk, so a different `awk` is a change that must pass the self-test.
2. `pack`: the package into `artifacts/`, which the demo consumes.
3. `demo-build`: `dotnet build demo -c Release`, the dev/runtime build (the static NativeAOT image is built and run by stages 6 and 7; this build and the suite of stage 3 are the JIT form).
4. `suite`: `docker/test/curl/run-suite.sh` removes what an earlier run left in the results folder, refuses to start
   when something already answers on the port, starts `ApiLiteDemo.dll` (which listens on `127.0.0.1:5088`), waits
   (30 s) until one transfer of `GET /openapi.json` succeeds (`curl` exits 0) with exactly 200 and the process it
   started is the only one that holds a listening socket bound to exactly `127.0.0.1:5088` (read from `/proc`), both
   before and after that answer. It keeps the served `/openapi.json` and `tools/list` as they were before any case
   (each must be an HTTP 200 and one well-formed JSON object; each file is written afresh and read back byte for
   byte; a store that cannot be read, or a file that cannot be written, while they are collected ends the run), runs
   every case, stops the demo and runs `coverage.sh check`. Its status is 0 only when the coverage check passed, no
   case failed and nothing went wrong in the run (`run_error`: a case function that is missing, listed twice, silent
   or that logged twice, a file that could not be written, `coverage.log` included).

The files in `docker/test/curl/`:

- `routes.txt`: the route list, R1 to R11 of SPEC-010 of the requirements-of-record spec, one row each (verb, path
  template, kind, the use cases of the route). Kind is `generated` (an action of a controller, so also in
  `/openapi.json`), `library` (mapped by `MapApiLite()`) or `app` (mapped by `demo/Program.cs`; its last column is the
  call as the sources spell it, which the check matches against every `Map` call).
- `tools.txt`: the MCP tools of the demo, served on R9.
- `lib.sh`, `lifecycle.sh`, `proc.sh`: the harness (cases, assertions, `run_cases`), the life of a case and the journals
  of the subshells (`lifecycle.sh`, sourced by `lib.sh`), and the demo process (address ownership, readiness). A case is
  `begin <route> <P|N|S> <UC-###.S#> <text>`, `api <verb> <path> ...` (one `curl`), `expect_*` assertions and
  `finish`. A case is open from `begin` to `finish`; its state (idle, open, closed) is kept in a file of the scratch
  folder, so a subshell sees the same state. A case is closed by `finish`: an assertion, a request (`api`, `send`,
  `peek` and what calls them) or a failure after it would be lost, so each is a run error. These are run errors too,
  each printed and counted, and a run is red when any was counted: a `begin` while a case is open, a `finish` when no
  case is open (it would write the data of the previous case again; nothing is written), a `begin` or a `finish`
  inside `$(...)` or `( )` (the data of the case is not shared with a subshell), a case function that returns with its
  case open, and a state file that is missing, unreadable or holds anything but idle, open or closed (the run fails
  closed). A failure recorded before `begin` (a preparation that failed, in the shell or in a subshell) is a failure
  of the case that begins next, which then FAILS; `finish` clears the failures, so a case never carries another's. A
  `fail` or a `run_error` inside a subshell is journaled, one line a record (a newline in the text is written as `\n`),
  to a file of the scratch folder. The main shell takes each record once: `begin` and `finish` the failures (a failure
  that no `finish` took is one run error each, counted by `run_cases` after the case), `run_cases` after each case and
  `suite_status` the run errors, and `outside_case_failures` both (status 1 for a run error too). A journal that cannot
  be read is a run error and keeps what it holds.
- `cases-items.sh`, `cases-fields.sh`, `cases-documents.sh`, `cases-mcp.sh`: the cases, one function per case, for
  R1-R4, for R5-R7 and R10, for R8 and R11, and for R9, R12 and the six tools.
- `jsonwalk.awk` (run through `jsonwalk.sh`), `cs-strip.awk`, `coverage.sh`: the strict JSON reader, the lexer for the
  scan of the C# sources, and the coverage check; `self-test.sh`, `selftest-lib.sh`, `harness-selftest.sh`,
  `plumbing-selftest.sh`, `round4-selftest.sh`, `coverage-selftest.sh`, `cyclomatic-selftest.sh`, `cyclomatic.awk`
  (an approximate line-by-line lexer, not an awk parser: a decision keyword may be followed by spaces or tabs before
  its parenthesis), `guards/`: their self-tests and guards; `run-suite.sh`: starts the demo, runs the cases, stops it
  (TERM, then KILL after 1.5 s, so a demo that ignores TERM cannot hang the stage), runs the check.

**What a case asserts.** Per route, the status, the body and the business outcome (an item created is read back, a
deleted one is gone). `expect_body` compares the answer with the expected text byte for byte; `expect_has`,
`expect_lacks` and `expect_match` read the body as text (NUL bytes removed, trailing newlines dropped), and the cases
that use them rely on the demo writing compact JSON, which System.Text.Json does. A header assertion needs the header
to be there and each of its values to be exactly the expected value (a `Content-Type` with a charset, or an `Allow`
list with one more verb, is not the same value). Only the headers of the final response count: an interim answer
(a `103`) or an earlier block of the header file is ignored. Every title carries the use case statement it verifies,
`[UC-002.S1] ...`, and a security case also carries `[SEC]`, `[SEC][UC-004.S1] ...` (§701.4): forged, missing and
malformed credentials, injection text and markup stored as data, mass assignment, boundary values, deep nesting and an
oversized body, path-shaped ids, header and verb abuse. Each MCP tool has a security case. A path id that is not a GUID
answers `400` and the cases assert it; a `DELETE` without the token is answered `401` before the id is read.

**A refusal changes nothing.** Every request, whichever helper sends it (`api`, or `send` for a preparation or
readback request), reads the whole store the demo lists (`GET /api/v1/items` and `GET /api/v1/fields`) first. When the
answer is a refusal (4xx or 5xx), the store is read again and must be byte for byte the same as before, compared as
files, so a trailing newline or a space is a difference; `expect_tool_error` and `expect_rpc_error` do the same for a
refusal that is an HTTP 200 answer. A refusal is a status of 4xx or 5xx, a tool result with `isError` true, or a
JSON-RPC error; a redirect and a transport failure are none. A store listing that is not an HTTP 200 answer holding
one strict JSON object with its array (`items`, `fields`) fails the case: an unreadable store is never taken for an
empty one. Cases that compare the store themselves (`store_state`, `expect_store_unchanged`) do so in addition.

**What makes a case fail, besides a failed assertion.** A case that made no assertion; a request whose status no
assertion checked; a preparation or readback request sent while the status of a request of the case was still
unchecked (it would hide that status); a readback (`readback`) that is not a 200 answer; no request of the case
reached its own route (a positive case must use the route's verb, a negative or security case may use another verb on
its path, a 405; attribution is by the request's own verb and path, not by what the case says); a refused request
that changed the store; a failure recorded inside a `$(...)` (it is kept in a file and read back by `finish`). The
requests a case sends only to get ready or to look count for nothing. A JSON-RPC answer must be an HTTP 200 answer and
one strict JSON object whose own `jsonrpc` is `"2.0"` and whose own `id` is the id of the call (members of nested
objects do not count), and then a top-level `result` object without `isError` true, or `result.isError` true, or
`error.code` as the case expects; `isError` is true, false or absent, any other value (a string, a number, null) makes
the answer no tool result (one function, `is_error_of`, reads it). A key written with an escape is read as the
character it spells (`"\u0069d"` is the key `id`, so it is `id` given twice), and the scan of the C# sources refuses a
unicode escape in code (`app.\u004dapGet` is `MapGet` to the compiler) while strings, characters and comments keep
theirs. `run_cases` registers every function name in `cases-expected.txt` before it runs
anything, runs each once, and fails a function that does not exist, returns non-zero, is listed twice or does not
append exactly one line to `cases.tsv`.

**What the coverage check proves** (`docker/test/curl/coverage.sh check`, which writes `coverage.log`):

- every row of `routes.txt` has a passing positive (P), a passing negative (N) and a passing security (S) case, and a
  passing case of the route cites a use case of its row;
- no case failed (the last line of `cases.tsv` too, with or without its newline), every case names a route of
  `routes.txt` and has the class P, N or S, every title cites `[UC-###]` in a leading tag and a security title `[SEC]`,
  and the case functions registered in `cases-expected.txt` are exactly the functions named in the fifth column of
  `cases.tsv`, each once. A route is cited by the use case id of a leading tag up to its first dot: `[UC-0071.S1]`
  does not cite UC-007, and a `[UC-007.S1]` in the text of a title cites nothing;
- the demo serves no route the list lacks: the served `/openapi.json` is read by the strict JSON reader (a document
  that is not one well-formed object is refused, as is a missing or empty file); its operations are exactly the
  `generated` rows of `routes.txt`, none named twice; and the `Map*` calls of the demo's sources (every `.cs` file
  under `demo/` but `bin`, `obj` and `gen`, read by `cs-strip.awk`, which removes comments and makes the text of every
  string inert; lines joined; `MapApiLite` excepted) are exactly the `source` column of the `app` rows, the same number
  of times each. The scan fails closed: what `cs-strip.awk` does not model (an interpolated raw string, an
  interpolated verbatim string, a preprocessor directive, a comment, string or hole that is not closed), a generic
  `MapName<T>` call and a `Map` name that is not called (a method group) make the stage fail with the form named,
  they are not counted or skipped. A route added to a controller, or mapped in code, with no row and no cases fails
  the stage until it has both;
- `tools/list` (read by tool name from `result.tools`, strictly, whatever the order of the properties) serves exactly
  the tools of `tools.txt`, none twice, and each was called with an accepted call (a 200 answer with a result), with a
  refused call (4xx or 5xx, a JSON-RPC error, `isError` true) and in a security case whose call was one of the two. A
  call that was neither is recorded as `invalid` and fails the check. An answer counts as accepted or as a JSON-RPC
  refusal only when it is one strict JSON object with `jsonrpc` `"2.0"`, the id of that call and exactly one of
  `result` and `error`, each an object (a refusal by HTTP status needs no body). A record of `tools-hit.tsv` that is
  not `<tool of tools.txt> TAB <ok|error|invalid> TAB <P|N|S>` fails the check, as does a tool name that is empty or
  that only differs by a space.

**Limits, stated.**

- The scan of the sources guards the repository's own demo sources and is not a C# parser. It sees one call per
  `Map*` expression: a `MapMethods` with a list of verbs registers several routes and counts as one; inside a string
  the characters `( ) , < >` are read as `_` and the word `Map` as `M_p` (a first argument that is a string with such
  a character is written that way in `routes.txt`); a route that reaches the server by reflection, from another
  assembly or through middleware is not seen.
- The two sources of the demo's routes (the served OpenAPI document and the scan) are not independent of the
  generator. The routes the library maps itself (R8, `/openapi.json`, and R9, `/mcp`; kind `library`) are classified
  by hand in `routes.txt` and their existence is tested; a route the library adds later is not found by any scan of
  `demo/`.
- The JSON reader (`jsonwalk.awk`, run through `jsonwalk.sh`, which also refuses a document that is not UTF-8 or a
  reader that failed) refuses a control character in a string, a number of 200 characters or more, nesting deeper than
  100, a duplicate key or a key with a dot among the members it reports as the members of the answer, and a key under
  `paths` that is not a path (an OpenAPI extension too). Operations, security requirements and tools are found by the
  kind of every container on the way. Duplicate keys elsewhere are found only where a count shows them (an operation or
  a tool named twice), and `\u` escapes are not decoded; the demo writes its JSON with System.Text.Json, which writes
  no key that needs one.
- A case counts for a security case by its class letter and its `[SEC]` title; the coverage check does not prove that
  the attack in it was refused, the assertions of the case do. Attribution of a case to its route is per case, not per
  assertion: a case that sends one request to its route and asserts on the answer of a request to another route
  would still count (no case does).
- The suite owns port 5088. The ownership check reads `/proc` once per probe and does not rule out a process id that
  is reused inside the container. It starts the demo with `ASPNETCORE_URLS` set to the address it probes (the demo of
  this commit ignores it, a later one honours it), and the demo listens on the address it hard-codes.
- The cases run in a fixed order against a fresh demo and depend on that order (the fields defined by R6 are published
  by R8 and R11). The store is compared per refused request, so a case that makes several requests is compared after
  each refusal it asserts, not after each request.

**Adding a route:** declare it in the demo, add its row to `routes.txt` (the use cases come from the spec; an `app` row
also names its `Map` call), and add its positive, negative and security cases to the `cases-*.sh` file of its group and
to the `CASES_*` list at the end of that file. A new MCP tool goes into `tools.txt` and gets an accepted call, a refused
call and a security case.

## Stock clients

A NativeAOT publish without warnings proves nothing about a wire protocol: the published binary has to answer a client
the project did not write (Architecture Decision v3, D8, on APIL-144). Stage 6 therefore runs, after the curl suite,
every client folder `docker/test/clients/<name>/` against the production image it started. A folder holds a
`Dockerfile` and `pass.txt`, the pass list; `docker/test/clients/README` is the contract of both and of the client's
output. The repository holds no client yet: with no folder the stage makes no extra call.

With one or more folders, `run.sh` (`run_stock_clients` in `docker/test/prod-target.sh`):

1. Checks every folder first: a name of lower-case letters, digits and dashes, a `Dockerfile` and a `pass.txt`.
2. Creates an `--internal` network in gateway mode `isolated` (IPv4 and IPv6), so that there is no route out and the
   Docker host has no address on it, checks what Docker made, and connects the demo to it under the name `demo`. A
   client is on that network only and gets no mount and no capability. The stage sets `SERVER_HOST=demo` for it and sets
   the proxy variables empty, because the Docker client would otherwise add the proxy of its own configuration,
   credentials included; the client's image and Docker add their own variables, such as `PATH`.

   With a client folder the stage needs **Docker Engine 28.0 or newer**, the first with gateway mode `isolated`: 25 and
   26 accept the option and ignore it, which leaves the host reachable, and 27 refuses it. On an engine that leaves the
   host an address the stage fails before any client runs. With no client folder there is no such requirement.
3. Builds and runs each client in turn, waiting at most 120 s for it to end, logs its output and verdict as
   `client-<name>.log` (the image build as `build-client-<name>.log`) and removes it.
4. Fails the stage when any client failed, after all of them ran.

A client fails when its image does not build or its container does not start, when it does not end in time or ends with
a status other than 0 (no failed case) and 1 (a failed case), when a status and the result lines disagree, when a case
it printed `FAIL` for is not listed as `expect-fail` with that exact reason, when an `expect-fail` case passed, when a
listed case printed no result, when a case printed two, and when the pass list is empty or has a line of neither form.
It fails too when Docker cannot say whether it ended, cannot give its whole output or cannot remove its container.

Client containers are removed before the demo, and the network after it, also when the stage fails. The containers,
images and network end in or carry the ident of the worktree (`apilite-client-<ident>-<name>`,
`apilite-client-<name>:<ident>`, `apilite-clients-<ident>`), so two worktrees do not stop each other's. The images stay
until `docker image rm`. Client packages are locked and have an intake note (§804.1), as the README says; the stage
does not check that.

## CI

`.github/workflows/ci.yml` has one job per stage that runs here, `unit`, `integration`, `curl-dev`, `curl-prod` and
`prod`, in that order, then the security stages `8 sast` (after `1 unit`), `9 leak` (after `3 curl-dev`) and `10 dast`
(after `6 curl-prod`), whose reports are kept as the workflow artifacts `sast-evidence`, `leak-evidence` and
`dast-evidence` whatever the verdict. Each of these stage jobs runs `docker/test/run.sh <stage>` on an `ubuntu-latest`
runner, and `curl-prod` then runs two NativeAOT probes of the validation rules (`tests/AotValidationProbe/run.sh` and the
two scripts of `tests/AotPatternProbe`) and one of what needs OpenSSL (`tests/AotOpenSslProbe/run.sh`), which use docker
only: no stage job installs a .NET SDK or runs a `dotnet`
command on the runner. The first validation probe also fails at any warning the NativeAOT publish of its image prints,
the native compile's included (`tests/AotValidationProbe/warnings.sh`).
`curl-prod` also runs the protocol probe (`tests/AotProtocolProbe/run.sh`, same warning gate): each `.cs` file there
but `Program.cs` and `GrpcAttribute.cs`, and `OperationCall.cs` in any case, must run a probe: it calls
`Probes.Add` from a `[ModuleInitializer]` and throws to fail; `OperationCall.cs` names the generated class
`<Class>_<Method>_<hash>Call`, `<hash>` being `OperationCallReader.StableHash` of
`<assembly>|<documentation ID of the method>` in 16 lowercase hex digits.
A stage job `needs` the one before it, so the first failing stage stops the run and the later
stage jobs are skipped (§701.5). Each job's log starts with the SDK and runtimes of
its stage (see "The SDK each run used"). There is no separate demo job: the demo's `--check` is the last step of
`integration`, after the pack, in the same container, as it is locally. `all` is not run in CI. The coverage gate runs
inside `unit` and `integration`, so it has no job. The first two job names (`1 unit`, `2 integration`) replace
`1 build and test`, `2 package` and `3 demo`: a branch-protection rule that requires the old names has to be changed
with this workflow.

One job, `quick build and pack`, is not a stage. It installs the SDK for `global.json` with `setup-dotnet` and runs
`dotnet build Neemle.ApiLite.slnx -c Release -warnaserror` and the `dotnet pack` of stage 2 without Docker, on the shared
self-hosted runners (labels `self-hosted`, `hel1-small`), which have no Docker, so no stage runs there. For a pull request
from a fork it runs on `ubuntu-latest` instead. It needs no job and no job needs it, so it reports a compile or packaging
error while the stages wait for a runner; a newer run of the same pull request cancels it, and a push run is never
cancelled. It runs no test, no package check and uploads nothing, so it replaces no stage and is no stage's evidence. The
repository defines no style check.

## Security stages

Three stages of `docker/test/run.sh` carry the security gates that no other stage runs: `sast` (8), `leak` (9) and `dast`
(10). Each is one `run.sh` target like the others, runs the same way on a developer's machine and on the runner, and has
its own job in `.github/workflows/ci.yml` (`8 sast` after `1 unit`, `9 leak` after `3 curl-dev`, `10 dast` after `6 curl-prod`).
None of them is part of `implemented` or `all`: they download tools or pull an image, which the stages a contributor runs
before a change goes up do not.

**The gate (R1).** The stages fail on the tool not running (a pin that does not match, a report that is missing or cannot
be read), on a gate that does not prove it is a gate (a rule class that did not fire on its planted source, a scan that
read fewer files than the repository holds, a scan that took fewer URLs than the demo declares routes) and on a finding at
the severity floor: a CodeQL result of level `error`, a ZAP alert of risk High, a leak verdict FAIL. Findings below the
floor are listed in the stage's results and do not fail it. A finding at the floor in first-party code is not met by an
exclusion (an exclusion narrows the scope, which voids what the scan counts for), by lowering the floor or by a fix hidden
in the item that added the stage: it is reported with its rule, file and severity and fixed by an item of its own.

**Pure gates.** What decides is a script that reads files and prints a verdict (`docker/test/security/sarif-gate.sh`,
`scope-check.sh`, `zap-gate.sh`, `leak-verdict.sh`), with canned samples next to them in `docker/test/security/samples`.
JSON is read by `jsonflat.awk`, a strict reader that flattens a document to `path<TAB>value` lines and refuses what is not
JSON, so no gate searches report text with a pattern, and a file that is missing, empty or cut is refused (exit 3), never
read as a scan that found nothing. `tests/shell/apil189-sast-gates.sh`, `apil189-dast-gates.sh` and
`apil189-leak-gates.sh` run each gate against its samples and each stage's plumbing against fakes, in the `unit` stage;
the mutations that each of their checks refuses are listed in the item (APIL-189).

### SAST

`run.sh sast` (stage.sh steps `sast-fetch`, `sast-install`, `sast-planted`, `sast-scan`) runs the CodeQL CLI over the
first-party C# in the test container.

- **The tool.** The language-complete bundle of release `codeql-bundle-v2.27.6` of `github/codeql-action` (CodeQL CLI
  2.27.6, `codeql/csharp-queries` 1.11.2), by machine (`codeql-bundle-linux64.tar.gz` or `codeql-bundle-linux-arm64.tar.gz`).
  Its size and SHA-256 are pinned in `docker/test/sast.sh` and verified before the bundle is unpacked, as
  `docker/test/sbom.sh` does for CycloneDX; the verified download stays in `.dev-data/codeql` and is verified again on every
  run. The extractor runs with `--build-mode=none`: it reads the source and has the .NET CLI resolve the references from
  NuGet, it compiles nothing. Nothing is added to a shipped assembly, a package or a PackCheck consumer.
- **The suite.** `docker/test/security/csharp-sast.qls`: the shipped `csharp-security-extended.qls`, imported whole, plus
  the hard-coded secret queries that no shipped security suite selects (`cs/hardcoded-credentials`,
  `cs/hardcoded-connection-string-credentials`, `cs/hardcoded-key`: precision low, or no precision tag). Nothing is
  removed or narrowed. The default threat models (remote) apply.
- **The planted self-check.** `sast-planted` writes a small ASP.NET Core project with one file per required rule class
  (`docker/test/security/planted-sources.sh`) and scans it with the same CLI, suite and flags as the real scan. Each class
  of `docker/test/security/sast-classes.tsv` must fire on its own plant: injection and dataflow (a request value into a SQL
  command or a process start), hard-coded secrets (a literal password and a literal key), unsafe deserialization (the type
  and the bytes named by the request) and insecure cryptography (DES, AES in ECB mode). A class that does not fire fails the
  stage; `rule-classes.txt` names the rule that covered each.
- **The scan.** `sast-scan` copies the repository without the names `.git`, `.dev-data`, `.dev-temp`, `artifacts`, `bin`
  and `obj` (caches, results and build output: no first-party source) and scans the copy, so `src`, `demo`, `scripts`,
  `tests` and any other folder with C# are in scope. `scope-check.sh` then requires every `*.cs` file of the repository
  outside those names to be listed in the SARIF as read by the extractor (the check keeps its own list of the names, which a
  shell test requires to equal the copy's). `sast-results.txt` lists every result by level, rule, file and line.
- **The evidence.** `sast.sarif` (tool, version, query packs, rule metadata with severity, every result, the files read),
  `sast-evidence.txt` (tool and bundle pin, suite, configuration, folders and number of files scanned, exclusions, severity
  mapping, the rule that covered each required class), `scope.txt`, `sast-results.txt`, `planted.sarif`. A CI run keeps them
  as the workflow artifact `sast-evidence` whatever the verdict.
- **Named residuals.** (1) The source the generators emit at build time is not in the repository and, because nothing is
  compiled, is not scanned; the generators' own source is. (2) The shell scripts under `docker/` and `tests/shell`, the
  Dockerfiles and the workflow are not C#: nothing here scans them. (3) The extraction is degraded where references do not resolve. In the scan copy the restore of the solution and of four
  projects fails (the packed `Neemle.ApiLite` package, which `artifacts` leaves out, and the local feed are not there),
  so types from them are unknown: the first run on GitHub had 42 compilation errors (17 in
  `src/Neemle.ApiLite.Generator/JsonCodecGenerator.cs`, the rest in `tests/`, `demo/` and `scripts/`, none in
  `src/Neemle.ApiLite.Runtime`) and 15 extraction errors among 3354 messages, and a flow that runs through an unknown type is
  not followed. The file-based programs of `scripts/` (`#:` directives) do not compile without a build. Two extractor
  crashes ("Index was outside the bounds of the array", in the code of a variable declaration) are in
  `src/Neemle.ApiLite.Generator/McpToolGenerator.cs`: that file is read (it is in the 865 files of the scope check) but part
  of it is not modelled, so the queries cannot see that part. The SARIF carries all of it as notifications; the stage does
  not fail on them, and a cadence record that cites a run states them.
  (4) The planted self-check shows that each class fires under
  this configuration, not that no defect of the class is left. (5) A result below level `error` does not fail the stage.
  (6) The CodeQL terms allow this use only for an open-source codebase (an OSI-approved licence) hosted on GitHub.com, as this
  repository is (MIT, public); if that stops being true the stage must stop with it.

### Leak profile

`run.sh leak` (steps `pack`, `demo-build`, `counters-fetch`, `counters-install`, `profile`) profiles the managed heap of the
demo under a fixed load.

- **The tool.** `dotnet-counters` 10.0.750501, whose size and SHA-512 are pinned in `docker/test/leak.sh` and verified before
  the install (the package comes from nuget.org into a feed of one verified file, as for CycloneDX).
- **The load.** The demo is the dev/runtime build of stage 3 (`demo/bin/Release/net10.0`, on `127.0.0.1:5088`; not the
  AOT build of the production image). `docker/test/security/leak-load.sh` is one round of requests that every route of
  `routes.txt` takes part in but `R6` (`POST /api/v1/fields` defines a field that stays, which would grow the store), and
  that leaves the store as it found it. One warm-up round, then six rounds of 100 iterations (`LEAK_PASSES`,
  `LEAK_ITERATIONS`). Every answer must have the status the stage-3 cases give it (200, 400, 401 or 404), or the stage
  fails: a load that does not do what it says proves nothing. The stage-3 suite itself cannot be run again on a demo that
  has run it (its cases depend on a fresh store), so the profile has its own fixed load.
- **The reading.** After each round the demo is left idle for 2 seconds and the `System.Runtime` counters are read for
  4 seconds. The figure of a pass is what the heap holds after the last collection: the sizes of generations 1 and 2, the
  large object heap and the pinned object heap at the last sample (`leak-series.tsv`); generation 0 is left out, because it
  is what the last allocations left and moves with them. The raw CSV of every pass, every size read (`leak-memory.tsv`)
  and `leak-verdict.txt` are kept. (The first run on GitHub read about 0.85 MB: generation 2 at 0.51 MB, generation 1 at
  0.27 MB, the pinned heap at 0.04 to 0.11 MB, the large object heap empty, and a working set of 90 MB.)
- **The verdict.** FAIL when the last pass's figure is more than 25 percent and more than 1 MiB above the first pass's, or
  is higher at each of the last three passes than at the one before and has risen by more than 256 KiB over them (the
  pinned heap creeps by some 20 KB a pass in the first run, which is the runtime's own buffers, not growth); a first figure
  of zero is refused, as no measurement. The constants are at the top of `docker/test/security/leak-verdict.sh`.
- **Named residuals.** It is a profile for growth under one fixed load, not a proof that nothing leaks: a leak that the load
  does not reach, one in unmanaged memory (only the managed heap sizes are judged; the working set is recorded, not judged),
  one that grows slower than the thresholds see in six rounds (about 1 MiB over the whole profile), and one that only the
  AOT build has, are not found. The heap is read without forcing a collection, so an object that survives only until the
  next collection of its generation can still be counted.

### DAST

`run.sh dast` (host side: the production image and ZAP; step `dast-gate` inside the test container) attacks the production
image of the demo with OWASP ZAP.

- **The target.** The container `run.sh` builds from `docker/demo/Dockerfile` and starts as for `curl-prod` (same image
  facts, same health probe), attacked on its own loopback, `http://127.0.0.1:8080`, from a ZAP container on its network
  (`--network container:<name>`). `docker/test/dast.sh` refuses any other address and any container but the one named
  `apilite-curl-prod-<ident>` before ZAP starts.
- **The tool.** `zap-api-scan.py` of `ghcr.io/zaproxy/zaproxy` by the digest of its multi-platform index (pinned in
  `docker/test/dast.sh`), as an active API scan, run once for the definition the demo serves at `/openapi.json` and once
  for the MCP route, which that document does not list (`docker/test/security/mcp-openapi.json`). The demo answers 401
  without its bearer token, so a ZAP hook (`docker/test/security/zap-hook.py`) puts the demo's fixed token on every request;
  `dast.sh` checks that it is still the token of `demo/Auth.cs`.
- **The gate.** `zap-gate.sh` holds each report (`zap-api.json`, `zap-mcp.json`) to no alert of risk High and to the number
  of URLs ZAP says it took (`Total of N URLs` in its log): at least the number of path templates the demo declares for the
  served definition (the `generated` rows of `routes.txt`), one for the MCP route. `dast-evidence.txt` names the tool image,
  the target, the scan, the figures of each report and the severity mapping; the reports (JSON and HTML) and logs are kept
  as the workflow artifact `dast-evidence`.
- **Named residuals.** The attack is what ZAP's own active rules do to the routes of the definitions it is given: the
  routes the library maps that are in neither document (`/openapi.json` itself and `/openapi-fields.json` are only read) are
  not attacked; everything runs as the one demo user, so no check of one user's access to another's data is made; Medium,
  Low and Informational alerts do not fail the stage; the image is pulled from ghcr.io, which is a network host the other
  stages do not use; ZAP's rule set is the one of the pinned image, not tuned to this API.

### Relation to the audit cadence (§806)

A run of these stages, its SARIF or its ZAP report is evidence. It is not a cadence record: a `SAST` or `DAST` record
(§806.3) is a comment on a served item that cites that evidence, and is filed by QA or the orchestrator after a run, never by
the item that added the stage. The leak profile has no cadence of its own. The first CI run of each stage is on the pull
request of APIL-189.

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
- Authorization escalation and isolation between the models of a host: applies; the isolation rows
  (one class of the integration project, named on the [migration page](migration-model-declaration.md#removed)),
  `SecPermissionGateTests`, `SecAuthorizationBuildGuardTests`,
  `SecOpenApiSecurityDeclarationTests`. The route template is read by one reader that the model gates, APILITE040 and
  the OpenAPI parameters share, read against ASP.NET Core's own route parser: `SecRouteTokenReaderTests`,
  `SecRouteTokenFormsTests`, `SecRouteTokenNameParityTests`, `SecRouteTokenFalsePositiveTests`,
  `SecRouteFixtureValidityTests` (unit) and `SecRouteTokenOpenApiTests` (integration). A template row that ASP.NET Core
  refuses (an unescaped inner brace) is scanner-only and labelled so.
- Input abuse (nested, malformed, non-UTF-8, null bytes, boundaries): applies; `SecRestBodyAbuseTests`,
  `SecJsonLiteValueBodyTests`, `SecMcpJsonRpcFramingTests`, `SecMcpFramingOrderTests`,
  `SecConfiguredMapBodyTests`, `SecRestConfiguredMapTests`, `SecJsonLiteAdapterGuardTests`,
  `SecJsonTextBoundaryTests`, `SecMcpHostEntryPointTests`
  (a request document that is not an object is `-32600`, text that is not valid is `-32700`; on the framing a method
  that is neither a string nor null is `-32600` with id `null`, after the `-32700` check).
- Input differences that are recorded, not changed: a repeated key in a configured map is refused by MCP and is
  last-wins on REST.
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
  `SecMcpGeneratedHostTests`, `SecRestAuthenticationTests` and the isolation rows (see above).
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

- `.dev-temp/test-results/<stage>/`: the stage's results, `unit.trx` (TRX) for `unit`, one `<step>.log` per step for
  every stage, and for `curl-dev` the suite's own files (`cases.tsv`, `coverage.log`, `demo-server.log`, the served
  `openapi.json` and `tools-list.json`). A stage's folder is emptied when the stage starts, and `implemented` and
  `all` empty every stage's folder before the first stage, so a stage that did not run has none.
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

Each stage is measured on its own and must reach 100% of lines, branches and methods of each of the three assemblies
by itself: the integration stage does not add to the unit stage. That is why the integration stage also runs the unit
project's tests (step `unit-tests-in-integration`, after the integration project's own): the same tests, run again under
the integration collector in a process of their own, cover the Generator, the Runtime and, in-process, the Runner, and
their registrations in the process-wide registry do not reach the integration tests. A stage's reports are all the
Cobertura files of its folder, merged by the gate. A test that is removed or weakened turns both stages red at the
coverage step. The integration stage's 100% is the union of the integration project's own tests and a second run of the
unit project, so it equals the unit stage by construction: a removed unit test turns both stages red, a removed
integration-project test does not (each stage's gate reads its own collector's Cobertura).

Nothing is left out of that measurement by design. What coverlet 10.1.1 leaves out, as observed in a real stage with
the settings of this repository: a class or a method that carries `[ExcludeFromCodeCoverage]` or `[ExcludeFromCoverage]`
(the second matched by name, in any namespace), a whole assembly that carries `[assembly: ExcludeFromCodeCoverage]`, and
what the settings exclude (by assembly, file or attribute, or by an `Include` that narrows the set). Hand-written
`[GeneratedCode]`, `[CompilerGenerated]` and `[Obsolete]` stayed in the report, class and method alike: they leave
nothing out. A report read alone cannot tell what was left out, so the gate would pass a smaller measured set.
`scripts/CoverageGate -- guard` fails the stage, in every mode (step `coverage-exclusion-guard`), when

- a `.cs` file of `src` holds `ExcludeFromCodeCoverage`, `ExcludeFromCoverage`, `GeneratedCode` or `CompilerGenerated`
  as a word, in code, a comment or a string (the text is scanned plain, no lexer; a longer identifier such as
  `GeneratedCodeAnalysisFlags` is another word). The first two drop code. The last two are tripwires and nothing more:
  coverlet 10.1.1 was not observed to drop anything for them, but hand-written use of either is an anomaly in this
  library and a collector upgrade could start honouring them (the lock file pins the version, so the flag is a cheap
  alarm). `[Obsolete]` is not flagged: it changes nothing in the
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
spelled with a unicode escape in C# (`\u0045xclude...`) is not seen; a `bin` or `obj` folder nested below
a project folder (`src/<P>/Sub/bin`) is compiled but skipped by the walk, so an excluded class in it is not seen; a
`.cs` file directly under `src`, outside any project folder, is not judged; non-`.cs` source (`.fs`, `.vb`) in an
ungated project is not judged; `.projitems` and any settings-file extension other than the four read are not scanned; a
nested project inside a shipped folder is not told from the folder it lies in (the guard keys on folders, not on
`.csproj`); the `Include` or `Update` word scan flags a file or package whose name contains a guarded word (`Compile
Include="Foo/ExcludeFromCodeCoverage.cs"`; waivable through `ExclusionGuard.Allowed`, none on the real tree); a dangling
`.cs` symbolic link makes the guard print a stack trace instead of a finding (the stage still ends red); and the
`Include` of `tests/coverage.runsettings` is not compared with `Gate.Shipped` (a later leaf). A follow-up (the coverage
settings read as data: `Include` equal to `Gate.Shipped`, `SkipAutoProps` not `true`, no filter element besides them;
and the escape spelling) is named and pending: none of it is done.

`scripts/CoverageGate` (a project, like `PackCheck`) reads the Cobertura files of a stage and prints lines, branches
and methods per shipped assembly. A line is one source line of a file, covered when any method on it ran; a branch is
one condition of one jump of one method on one line, so the branches of two methods that share a source line are
counted for each (a half-covered branch cannot hide behind a covered one of the other method); a method is one class,
name and signature, covered when any of its lines ran; the same item in two files counts once, with the larger hit
count. Shares print with the digits it takes not to read 100% (29999 of 30000 is 99.997%). `enforce` prints the table
and exits 1 below 100% of any of the three, for an assembly with no data at all, and for one that holds no line or no
method (0 of 0 is not 100%): **it is the default of a stage**, so `docker/test/run.sh unit`, `integration` and
`implemented` fail at the `coverage` step (`coverage.log`) when any assembly is below 100% in either stage, and a later
stage then does not run. `report` prints the same table and exits 0: set `APILITE_COVERAGE_MODE=report` while
iterating, for example together with `APILITE_TEST_FILTER`; a run like that is never a stage verdict.

What "100%" means here: 100% of the branch conditions that carry a line element in the Cobertura file (5277 in each
stage today, summed over the three assemblies). coverlet's own header counts 8 more conditions that no line element
carries (5285 in all): 4 in `JsonCodecGenerator.<StructuredRoots>d__14` and 2 in `McpSchemaWalk` were attributed when
this was first measured, the other 2 are not. The gate does not read them, so a stage could read 100% in the gate and
below 100% in coverlet's header; today the header reads 5285 of 5285 in the unit run, which each stage holds. The cause
inside coverlet is not identified. Until a follow-up decides how those conditions are gated (on class branch rate too,
or a recorded waiver), the gate's 100% is that of the conditions with a line element.

`scripts/CoverageGaps.cs` is the work list, never a verdict: it prints, per class, the uncovered methods, the uncovered
lines (each named by its file, so a covered line 5 of one part of a partial class does not hide an uncovered line 5 of
another) and the lines with a branch that is not taken, which is what the next test has to reach. A stage runs it
before `enforce`, so the list is in `coverage-gaps.log` and on the console when the gate fails; its own `selftest`
(a partial class whose two files share a line number) runs first, as `coverage-gaps-self-test`.

`selftest` writes Cobertura files of its own and checks that `enforce` accepts a complete one and, for each of the
three assemblies, written out in the self-test and not read from the gate's own list, refuses each planted gap naming
it and its share: an uncovered line, branch or method, a second method that is not run, a branch shared by two methods
on one line, a package with no class, and 29999 of 30000 lines, branches and methods; it also refuses each assembly
absent and a report with nothing. It then plants every guard rule above (each exclusion form, a project that compiles
source and is not shipped, the folders the walk skips and reads, the `Include` and `Update` attributes, a symlinked
folder), the forms that are not exclusions and the allow-list into trees of its own and checks the guard judges each.
Each stage runs it first (`coverage-gate-self-test.log`), then the gaps self-test and the gaps list, then prints the
table (`coverage.log`), then runs the guard last (`coverage-exclusion-guard.log`), so a red guard still leaves the
table in the log and on the console; the stage ends red.

`APILITE_TEST_FILTER` takes a `dotnet test --filter` expression for the unit stage's test step while a leaf is iterated
(for example `FullyQualifiedName~Runtime`); the coverage of such a run is that of the selected tests only, so it needs
`APILITE_COVERAGE_MODE=report`, and a stage verdict is only ever a run without either variable.

The test projects restore from a committed `packages.lock.json` each (`RestorePackagesWithLockFile`), so the content
hash of every package they use is pinned; on CI (`ApiLiteOnCi`) the restore is locked and any drift fails. The `src`
projects are not locked. A change of a dependency version changes the lock files in the same commit.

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
  (`docker/demo/Dockerfile`, `.dockerignore`, `docker-compose.yml`, `.env`), read from the files, and a table of
  mutants of those files it must refuse; see [demo-image.md](demo-image.md).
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
- `apil189-sast-gates.sh`, `apil189-dast-gates.sh` and `apil189-leak-gates.sh`, as container user 1000:1000: the gates of
  the security stages against canned input, and each stage's plumbing against fakes (see [Security stages](#security-stages)).
- `apil227-misplaced-linking.sh`, `apil227-linking-argument.sh` and `apil227-expect-delay.sh`, as container user
  1000:1000: the demo image policy refuses `StaticOpenSslLinking` set on the pack and not on the publish, and its text
  inside another property; `expect` of `tests/AotOpenSslProbe/run.sh` does not wait after an answer that holds what it
  expects.
- `apil228-publish-warnings.sh`, as container user 1000:1000: the publish warning gate
  `tests/AotValidationProbe/warnings.sh`, against canned build logs: it refuses the three warnings of the OpenSSL shim,
  a cmake, linker or trim warning, and a log whose publish step is missing or did not run; it passes a publish with no
  warning, a NuGet audit warning (`NU1901` to `NU1904`) and a warning of another step.
- `apil228-audit-substring.sh`, as container user 1000:1000: the gate refuses a compiler warning whose message quotes an
  audit warning code.
- `stock-clients.sh`, as container user 1000:1000: the stock-client step of stage 6 against a fake `docker` (see
  [Stock clients](#stock-clients)): with no client folder the calls are unchanged; a planted failing client, a listed
  case that did not run, a wrong or passing expected failure, a wrong exit status, a client that does not build, start
  or end, a network with an address of the Docker host and a broken folder each fail the stage for their own reason;
  CRLF line ends are read as LF; what a killed run left is removed first; a client container gets the internal network,
  `SERVER_HOST` and empty proxy variables, is removed before the demo and is named after its worktree.
- `stock-clients-review-speed.sh`, as container user 1000:1000: the time Docker takes to answer counts toward a
  client's deadline.
- `stock-clients-review-speed-r2.sh`, as container user 1000:1000: a client whose end is read after the deadline is
  taken as timed out.
- `stock-clients-review-security-r3.sh`, as container user 1000:1000: a proxy of the Docker client's configuration does
  not reach a client's container.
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
- **Consumer J, the same peer under the other build modes.** With `ApiLitePreCompile=true` and
  `ApiLitePreCompileReadPeers=false`: `CONSUMER_J_COUNT` (not exactly one APILITE031 per type at its source
  declaration, or another diagnostic) and `CONSUMER_J_EQUAL` (the runner's files and the default-mode files differ in
  name or text, or the compiler wrote a file). Reading peers: `CONSUMER_J_READ` (an ApiLite diagnostic, a file the
  compiler wrote, or runner files that differ from those of the source twin). And `CONSUMER_J_RUNNER` (the
  runner prints other diagnostics than it does with no peer; the oracle is a json.lite build property the runner
  refuses, so an empty list on either side fails too). With `ApiLiteRuntimeOnly=true`, and with the package
  reached through another project, the peer present: `CONSUMER_J_RUNTIMEONLY` (an APILITE031, an analyzer exception, a
  generated ApiLite file, or no peer tree at all, which would make the silence an empty build).

- **Consumer V, the validation rules.** `ValidationBodies.cs` uses every validation attribute. It is built in the
  compiler and with `ApiLitePreCompile=true`, without and with `ApiLiteValidationErrors=list` and
  `ApiLitePublishValidation=true`. Codes: `CONSUMER_V_DIAGNOSTIC` (an ApiLite diagnostic), `CONSUMER_V_EQUAL` (the
  runner's files and the compiler's differ), `CONSUMER_V_LIST` and `CONSUMER_V_PUBLISH` (the property did not reach the
  generators) and `CONSUMER_V_PEER`: a second peer generator adds a validation attribute to an existing member and a new
  property, the build must report the property alone and the program must accept a value the added rules would refuse.

- **Consumer PR, other generators under pre-compile.** Stand-in peer generators built by the check, and the packed
  package with `ApiLitePreCompile=true`. The oracle of a value is the twin: the same project with the peer's text in
  source. Codes: `CONSUMER_PR_PEER` (a stand-in peer did not build), `CONSUMER_PR_VALUES` (the values and the added
  member of a peer do not give the twin's files or diagnostics), `CONSUMER_PR_P6` (a disagreeing schema constant is not
  `APILITE013` once), `CONSUMER_PR_NEWER` (a peer built against a newer compiler than the package's is not read),
  `CONSUMER_PR_BINCORE` (such a peer is not read where MSBuild's compiler folder has no `bincore`),
  `CONSUMER_PR_INPUTS` (a value from an additional file, a build property and file metadata is not read),
  `CONSUMER_PR_SETTINGS` (a peer does not read the optimization level, overflow check or platform of the build),
  `CONSUMER_PR_COMPILE` (a peer's file is compiled or written), `CONSUMER_PR_INCREMENTAL` (an unchanged build rewrites,
  a changed input does not reach the output, or two clean builds differ), `CONSUMER_PR_UNCHANGED` (reading on and off
  differ for hosts with the framework's generators, the demo, demo-phone or unused peer types), `CONSUMER_PR_FAILING`
  (a peer that cannot load and one that throws are not one warning each), `CONSUMER_PR_STJ_AOT` (stj with `PublishAot`)
  and `CONSUMER_PR_OFF` (reading off does not give the output without the peer, or names the SDK's compiler).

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

- **Exposure.** The compiler is a build-time tool of the demo, used in the test container (the restore of the demo in
  stage `integration`, and in stage `curl-dev`'s `demo-build`) and, since APIL-202, in the build stage of
  `docker/demo/Dockerfile` (stages 6 and 7 and the `docker compose up --build` of a user, on the Alpine SDK, where the
  compiler it restores, 10.0.16 when APIL-161 ran it, is outside the advisory). The compiler is not part of any image
  that runs. The demo is not packed into `Neemle.ApiLite`, and nothing of that package reaches a consumer.
  `Directory.Build.props` lists `NU1903` in `WarningsNotAsErrors`, so the strict build does not fail on it, and the
  publish of the demo image exempts `NU1901` to `NU1904` the same way.
- **Decision.** Nothing is pinned any more: the exception is for the NuGet package `Microsoft.DotNet.ILCompiler`, which
  the floating SDK adds for the demo's `PublishAot`, and it covers the test stages and the build stage of the demo image. The SDK tag floats within 10.0,
  so a build that has pulled the current SDK restores a patched compiler with no change to any file.
- **Review by 2026-12-19.** By then a build with the floating SDK restores `Microsoft.DotNet.ILCompiler` 10.0.14 or
  later and this entry is removed, or the exception is renewed here with a new date.

### Updating the SDK image

The project never pins an exact version of an image. The SDK is named on the `FROM` line of `docker/test/Dockerfile`
(and, with the same tag plus `-alpine`, on the build stage of `docker/demo/Dockerfile`) by its major version only,
`mcr.microsoft.com/dotnet/sdk:10.0`: no patch number and no digest. The tag floats within 10.0, so Docker takes the
latest SDK of the series when it builds. The test image built from it is named by `run.sh` ("The test image name"),
which hands the name to `compose.yml`. To take a newer patch:

1. `docker pull mcr.microsoft.com/dotnet/sdk:10.0` (and `docker pull mcr.microsoft.com/dotnet/sdk:10.0-alpine` for the
   build stage of the demo image; its final stage, `scratch`, is not pulled), then
   `docker image inspect mcr.microsoft.com/dotnet/sdk:10.0 --format '{{json .Config.Env}}'` shows the
   `DOTNET_SDK_VERSION` and `DOTNET_VERSION` it now is.
2. Rebuild: `run.sh` builds `docker/test/Dockerfile` on every run; Docker reuses the cached layers of the earlier SDK
   until the base image changed, which the pull above has done.
3. To move to the next major (11.0), change the tag on the `FROM` line of `docker/test/Dockerfile` and on the SDK
   `FROM` line of `docker/demo/Dockerfile`; the shell test `apil17-demo-image-policy.sh` fails when the demo's SDK tag is
   not the test image's plus `-alpine`, or when a `FROM` carries a patch number or a digest.
4. Check that the SDK still satisfies `global.json`, then run `docker/test/run.sh implemented` and commit the change
   together with its result.
