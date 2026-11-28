#!/usr/bin/env bash
# One test stage, inside the container that docker/test/run.sh starts (the repository is mounted at /src). Not meant to
# be run on the host: use docker/test/run.sh.
#
# Every step runs under errexit and pipefail: a step's output goes through tee into its log, and the step's own exit
# status, not tee's, decides. The first failing step ends the stage with that status.
set -euo pipefail

if [ "$#" -ne 1 ]; then
  echo "usage: docker/test/stage.sh <unit|integration> (inside the test container; use docker/test/run.sh)" >&2
  exit 2
fi
readonly stage="$1"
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
readonly results="/src/.dev-temp/test-results/$stage"
mkdir -p "$results"
cd /src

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
  "$@" 2>&1 | tee "$results/$current.log"
  current=""
}

build() {
  step build dotnet build Neemle.ApiLite.slnx -c Release -warnaserror
}

case "$stage" in
  unit)
    build
    step test dotnet test tests/Neemle.ApiLite.Tests/Neemle.ApiLite.Tests.csproj -c Release --no-build \
      --logger "trx;LogFileName=unit.trx" --logger "console;verbosity=normal" --results-directory "$results"
    ;;
  integration)
    build
    step runner-self-test dotnet src/Neemle.ApiLite.Runner/bin/Release/net10.0/Neemle.ApiLite.Runner.dll --self-test
    step pack dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1
    step packcheck-package dotnet run scripts/PackCheck.cs -- package artifacts
    step packcheck-demo-guard-self-test dotnet run scripts/PackCheck.cs -- demo-guard-self-test
    step packcheck-demo-guard dotnet run scripts/PackCheck.cs -- demo-guard
    step demo-check dotnet run --project demo -c Release -- --check
    current="demo-check"
    # The demo reports every check and ends with "demo ok" only when all of them passed.
    grep -qx 'demo ok' "$results/demo-check.log"
    current=""
    ;;
  *)
    echo "stage.sh: no stage '$stage' (unit or integration)" >&2
    exit 2
    ;;
esac
echo "--- $stage: PASS"
