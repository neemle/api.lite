#!/usr/bin/env bash
# The container half of docker/test/run.sh: every change to the repository's output folders happens here, inside the
# test container, never on the host. Not meant to be run on the host: use docker/test/run.sh.
#
#   stage.sh clean <stage>...      drop those stages' results
#   stage.sh prepare <stage>       drop the stage's results and create its results folder and the NuGet caches
#   stage.sh log <stage> <name>    copy standard input to the console and to the stage's <name>.log
#   stage.sh sdk <stage>           print the SDK and the runtimes this container resolved to, and keep them in the
#                                  stage's sdk-info.log, so every run's log names what it ran on (not for curl-prod
#                                  and prod: their steps run no dotnet, and run.sh logs the image's runtime instead)
#   stage.sh run <stage>           run the stage's steps (unit, integration, curl-dev, curl-prod, prod, sast, dast or leak)
#
# Symbolic links: before it changes anything, every command checks that each output folder is a real folder or absent.
# A link swapped in after that check is resolved inside this container, whose only view of the host is the repository
# mounted at /src, so no deletion or write here can reach a host path outside the repository.
#
# Every step runs under errexit and pipefail: a step's output goes through tee into its log, and the step's own exit
# status, not tee's, decides. The first failing step ends the stage with that status.
set -euo pipefail

# EUID is bash's own effective UID, read-only; no function or PATH entry named id can change it.
case "$EUID" in
  '' | *[!0-9]*)
    echo "stage.sh: refused: the effective UID '$EUID' is not a number" >&2
    exit 2
    ;;
esac
if [ "$EUID" -eq 0 ]; then
  echo "stage.sh: refused: running as root (UID 0)" >&2
  exit 2
fi

refuse() {
  echo "stage.sh: refused: $*" >&2
  exit 2
}

usage() {
  refuse "usage: stage.sh <clean <stage>...|prepare <stage>|log <stage> <name>|sdk <stage>|run <stage>>" \
    "(use docker/test/run.sh)"
}

# The repository root: /src in the container (this file is /src/docker/test/stage.sh).
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
readonly repo

# The same folders run.sh checks before it starts a container, outermost first: one list, in its own file.
# shellcheck source=docker/test/output-dirs.sh
source "$repo/docker/test/output-dirs.sh"
check_output_dirs() {
  local dir
  for dir in $output_dirs; do
    if [ -L "$repo/$dir" ]; then
      refuse "$dir is a symbolic link; the stages write only into real folders of the repository"
    fi
    if [ -e "$repo/$dir" ] && [ ! -d "$repo/$dir" ]; then
      refuse "$dir exists and is not a folder"
    fi
  done
}

# refuse_if_link <file> <name shown>: a log that is a symbolic link would make tee write through it, so it is refused.
# Every command that writes a log (step, log) calls this right before it opens the file.
refuse_if_link() {
  [ ! -L "$1" ] || refuse "$2 is a symbolic link; the logs are real files of the stage's results folder"
}

check_stage() {
  case "$1" in
    unit | integration | curl-dev | curl-prod | prod | sast | dast | leak) ;;
    *) refuse "no stage '$1' (unit, integration, curl-dev, curl-prod, prod, sast, dast or leak)" ;;
  esac
}

# The stages whose steps run dotnet: only those have an SDK to report.
check_sdk_stage() {
  case "$1" in
    unit | integration | curl-dev | sast | leak) ;;
    *) refuse "no stage '$1' with an SDK to report (unit, integration, curl-dev, sast or leak)" ;;
  esac
}

[ "$#" -ge 2 ] || usage
readonly command="$1"
shift
case "$command" in
  log) check_stage "$1" ;;
  sdk) check_sdk_stage "$1" ;;
  *)
    for stage in "$@"; do
      check_stage "$stage"
    done
    ;;
esac
check_output_dirs

case "$command" in
  clean)
    for stage in "$@"; do
      rm -rf "$repo/.dev-temp/test-results/$stage"
    done
    exit 0
    ;;
  prepare)
    [ "$#" -eq 1 ] || usage
    rm -rf "$repo/.dev-temp/test-results/$1"
    mkdir -p "$repo/.dev-temp/test-results/$1" "$repo/.dev-data/nuget" "$repo/.dev-data/nuget-http" \
      "$repo/.dev-data/codeql" "$repo/artifacts/.demo-packages"
    # ZAP runs as the user of its image, not as the calling user, and writes its reports into the stage's folder.
    if [ "$1" = dast ]; then chmod 0777 "$repo/.dev-temp/test-results/dast"; fi
    check_output_dirs
    exit 0
    ;;
  log)
    [ "$#" -eq 2 ] || usage
    case "$2" in
      '' | *[!a-z0-9-]*) refuse "log name '$2' is not lower-case letters, digits and dashes" ;;
    esac
    [ -d "$repo/.dev-temp/test-results/$1" ] || refuse ".dev-temp/test-results/$1 does not exist (run prepare first)"
    refuse_if_link "$repo/.dev-temp/test-results/$1/$2.log" "$1/$2.log"
    tee "$repo/.dev-temp/test-results/$1/$2.log"
    exit 0
    ;;
  run | sdk)
    [ "$#" -eq 1 ] || usage
    ;;
  *)
    usage
    ;;
esac

readonly stage="$1"
readonly results="$repo/.dev-temp/test-results/$stage"
[ -d "$results" ] || refuse ".dev-temp/test-results/$stage does not exist (run prepare first)"
cd "$repo"

current=""
on_exit() {
  local status=$?
  if [ "$status" -ne 0 ] && [ -n "$current" ]; then
    echo "--- $stage/$current: FAILED (exit $status); log: .dev-temp/test-results/$stage/$current.log" >&2
  fi
}
trap on_exit EXIT

# step <name> <command...>: runs the command, writing its output to the console and to <results>/<name>.log.
step() {
  current="$1"
  shift
  echo "--- $stage/$current: $*"
  refuse_if_link "$results/$current.log" "$stage/$current.log"
  "$@" 2>&1 | tee "$results/$current.log"
  current=""
}

# The SDK the image resolved to and the runtimes beside it: the owner's decision is a base image that floats on its
# major version, so a log has to say which one it ran on.
sdk_info() {
  dotnet --version
  dotnet --list-runtimes
}

if [ "$command" = sdk ]; then
  step sdk-info sdk_info
  exit 0
fi

checksums() {
  local packages=(artifacts/*.nupkg)
  if [ ! -e "${packages[0]}" ]; then
    echo "checksums: no nupkg in artifacts" >&2
    return 1
  fi
  sha256sum "${packages[@]}" > "$results/SHA256SUMS"
  sha256sum -c "$results/SHA256SUMS"
}

build() {
  step build dotnet build Neemle.ApiLite.slnx -c Release -warnaserror
}

# The test step with the coverage collector. SDK 10.0.404 (the image floats on 10.0) fails the step, although every test
# passed, when the session directory under /tmp can be read by other users ("The test session directory ... can be
# accessed by users other than its owner"); the mask makes it private for this step only. The verification stays on
# (VSTEST_DISABLE_ARTIFACTS_DIRECTORY_VERIFICATION is not set).
collected_test() {
  local name="$1" mask
  shift
  mask="$(umask)"
  umask 077
  step "$name" "$@"
  umask "$mask"
}

# The coverage of the stage's own test run (APIL-15, APIL-20, docs/testing.md): the gate checks itself against planted
# gaps, the gaps are listed (what is not covered), then the table per shipped assembly is printed and fails the stage
# (exit 1) below 100% of lines, branches or methods of any of them: enforce is the default. Then the exclusion guard
# fails the stage when src or the coverage settings leave code out of the measurement (in every mode). The guard runs
# last so that a red guard still shows the table. APILITE_COVERAGE_MODE=report prints the same table and never fails the
# stage: an iteration aid for a filtered run, never a stage's verdict.
coverage() {
  return 0 # PROBE BRANCH ONLY: reach self-test, pack and PackCheck with untested prototype code
  step coverage-gate-self-test dotnet run --project scripts/CoverageGate -- selftest
  step coverage-gaps-self-test dotnet run scripts/CoverageGaps.cs -- selftest
  step coverage-gaps dotnet run scripts/CoverageGaps.cs -- "$results"
  step coverage dotnet run --project scripts/CoverageGate -- "${APILITE_COVERAGE_MODE:-enforce}" "$results"
  step coverage-exclusion-guard dotnet run --project scripts/CoverageGate -- guard "$repo"
}

demo_check() {
  local name="$1"
  step "$name" dotnet run --project "$2" -c Release -- --check
  current="$name"
  # The demo reports every check and ends with "demo ok" only when all of them passed.
  grep -qx 'demo ok' "$results/$name.log"
  current=""
}

# Empty means every test; the selection is an iteration aid and never the stage's verdict.
filter=()
if [ -n "${APILITE_TEST_FILTER:-}" ]; then filter=(--filter "$APILITE_TEST_FILTER"); fi

case "$stage" in
  unit)
    build
    collected_test test dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release \
      --no-build "${filter[@]}" --logger "trx;LogFileName=unit.trx" --logger "console;verbosity=normal" \
      --results-directory "$results" --collect "XPlat Code Coverage" --settings tests/coverage.runsettings
    coverage
    # The names of the tests the project holds, one log per run (APIL-24 compares them before and after a move).
    step list-tests dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release --no-build \
      --list-tests
    ;;
  integration)
    build
    collected_test test dotnet test tests/Neemle.ApiLite.IntegrationTests/Neemle.ApiLite.IntegrationTests.csproj \
      -c Release --no-build --logger "trx;LogFileName=integration.trx" --logger "console;verbosity=normal" \
      --results-directory "$results" --collect "XPlat Code Coverage" --settings tests/coverage.runsettings
    # Each stage reaches the coverage gate on its own (docs/testing.md): this one runs the unit tests again, in a
    # process of their own, under its own collector. Their global registrations do not reach the integration tests.
    collected_test unit-tests-in-integration dotnet test \
      tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release --no-build \
      --logger "trx;LogFileName=integration-unit.trx" --logger "console;verbosity=normal" \
      --results-directory "$results" --collect "XPlat Code Coverage" --settings tests/coverage.runsettings
    coverage
    step list-tests dotnet test tests/Neemle.ApiLite.IntegrationTests/Neemle.ApiLite.IntegrationTests.csproj \
      -c Release --no-build --list-tests
    step runner-self-test dotnet src/Neemle.ApiLite.Runner/bin/Release/net10.0/Neemle.ApiLite.Runner.dll --self-test
    step pack dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
    step sbom-fetch bash docker/test/sbom.sh fetch "$results/sbom-tool"
    step sbom-install bash docker/test/sbom.sh install "$results/sbom-tool"
    step sbom-generate bash docker/test/sbom.sh generate "$results/sbom-tool" "$results"
    step checksum checksums
    step packcheck-package dotnet run --project scripts/PackCheck -- package artifacts
    step packcheck-demo-guard-self-test dotnet run --project scripts/PackCheck -- demo-guard-self-test
    step packcheck-demo-guard dotnet run --project scripts/PackCheck -- demo-guard
    demo_check demo-check demo
    demo_check demo-phone-check demo-phone
    ;;
  curl-dev)
    # The stage-3 curl suite (docker/test/curl, docs/testing.md): the self-tests of its harness and of its
    # coverage check first, then the demo is packed against the local feed and built as the dev/runtime build,
    # then the suite starts it and drives every route with curl.
    step self-test bash docker/test/curl/self-test.sh
    step pack dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
    step demo-build dotnet build demo -c Release
    step suite bash docker/test/curl/run-suite.sh "$results"
    ;;
  sast)
    # Stage 8 (docs/testing.md "SAST"): CodeQL over the first-party C#. The pinned bundle is downloaded and verified,
    # then unpacked; the planted sources prove that each required rule class fires under the configuration that then
    # scans the repository (docker/test/sast.sh).
    step sast-fetch bash docker/test/sast.sh fetch "$repo/.dev-data/codeql"
    step sast-install bash docker/test/sast.sh install "$repo/.dev-data/codeql"
    step sast-planted bash docker/test/sast.sh planted "$repo/.dev-data/codeql" "$results"
    step sast-scan bash docker/test/sast.sh scan "$repo/.dev-data/codeql" "$results"
    ;;
  leak)
    # Stage 9 (docs/testing.md "Leak profile"): the demo is packed against the local feed and built as the dev/runtime
    # build, then dotnet-counters (pinned, verified) reads its heap after each round of a fixed load.
    step pack dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
    step demo-build dotnet build demo -c Release
    step counters-fetch bash docker/test/leak.sh fetch "$results/counters-tool"
    step counters-install bash docker/test/leak.sh install "$results/counters-tool"
    step profile bash docker/test/leak.sh profile "$results/counters-tool" "$results"
    ;;
  dast)
    # Stage 10 (docs/testing.md "DAST"): docker/test/run.sh started the production image of the demo and ran ZAP against
    # it on the host's Docker; this step holds the reports to the severity floor and to the routes they must have taken.
    step dast-gate bash docker/test/dast.sh gate "$results"
    ;;
  curl-prod | prod)
    # Stages 6 and 7 (docs/testing.md): the same suite, unchanged, against a demo that docker/test/run.sh started (the
    # production image, or the root docker-compose.yml stack) and whose network this container shares. SUITE_BASE, the
    # url of that demo, comes from run.sh; the suite refuses to start without it.
    step suite bash docker/test/curl/run-remote.sh "$results"
    ;;
esac
echo "--- $stage: PASS"
