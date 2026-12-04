#!/usr/bin/env bash
# APIL-13: the container half (docker/test/stage.sh) refuses an output folder that is a symbolic link before it deletes,
# creates or writes anything, and does its job on real folders. Run by docker/test/run.sh in stage unit, as a non-root
# container user with no network and the repository mounted read-only; every file it touches is in its own mktemp
# fixture.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

# A stand-in for dotnet: a stage that got past its checks would print this instead of building.
dotnet() { echo "UNEXPECTED_DOTNET"; }
export -f dotnet

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# new_case <name>: a copy of stage.sh in <fixture>/<name>/repo, real output folders, and an outside folder holding a
# sentinel where a link would lead.
new_case() {
  case_dir="$fixture/$1"
  case_repo="$case_dir/repo"
  outside="$case_dir/outside"
  mkdir -p "$case_repo/docker/test" "$case_repo/.dev-temp/test-results/unit" "$outside/test-results/unit"
  cp "$repo/docker/test/stage.sh" "$case_repo/docker/test/stage.sh"
  cp "$repo/docker/test/output-dirs.sh" "$case_repo/docker/test/output-dirs.sh"
  printf 'keep\n' > "$outside/test-results/unit/sentinel"
  printf 'keep\n' > "$outside/sentinel"
}

# expect_refused <label> <args...>: stage.sh must exit 2 and leave both outside sentinels and no outside log.
expect_refused() {
  local label="$1" status=0
  shift
  printf 'line\n' | bash "$case_repo/docker/test/stage.sh" "$@" > "$case_dir/$label.log" 2>&1 || status=$?
  [ "$status" -eq 2 ] || fail "$label: exit $status, expected 2: $(cat "$case_dir/$label.log")"
  [ -f "$outside/test-results/unit/sentinel" ] || fail "$label: deleted data through the link"
  [ -f "$outside/sentinel" ] || fail "$label: deleted data through the link"
  if [ -e "$outside/shell-x.log" ] || [ -e "$outside/test-results/unit/shell-x.log" ]; then
    fail "$label: wrote a log through the link"
  fi
  if grep -q UNEXPECTED_DOTNET "$case_dir/$label.log"; then
    fail "$label: ran a step past the check"
  fi
}

for link in .dev-temp .dev-temp/test-results .dev-temp/test-results/unit; do
  for args in "clean unit integration" "prepare unit" "log unit shell-x" "run unit"; do
    name="$(printf '%s-%s' "$link" "$args" | tr -c 'a-z0-9' '-')"
    new_case "$name"
    rm -rf "${case_repo:?}/$link"
    case "$link" in
      .dev-temp) ln -s "$outside" "$case_repo/$link" ;;
      .dev-temp/test-results) ln -s "$outside/test-results" "$case_repo/$link" ;;
      .dev-temp/test-results/unit) ln -s "$outside/test-results/unit" "$case_repo/$link" ;;
    esac
    # shellcheck disable=SC2086 # args is a list of words on purpose
    expect_refused "$name" $args
  done
done

# Real folders: prepare creates, log writes, clean removes, all inside the fixture's repository.
new_case real
bash "$case_repo/docker/test/stage.sh" prepare unit > "$case_dir/prepare.log" 2>&1 \
  || fail "real prepare: $(cat "$case_dir/prepare.log")"
[ -d "$case_repo/.dev-temp/test-results/unit" ] || fail "real prepare: no results folder"
[ -d "$case_repo/.dev-data/nuget" ] || fail "real prepare: no NuGet cache folder"
printf 'logged\n' | bash "$case_repo/docker/test/stage.sh" log unit shell-x > /dev/null 2>&1 || fail "real log failed"
grep -qx logged "$case_repo/.dev-temp/test-results/unit/shell-x.log" || fail "real log: the line is not in the log"
bash "$case_repo/docker/test/stage.sh" clean unit > /dev/null 2>&1 || fail "real clean failed"
[ ! -e "$case_repo/.dev-temp/test-results/unit" ] || fail "real clean: the results folder is still there"

[ "$failures" -eq 0 ]
echo "PASS apil13-stage-boundary: stage.sh refused every linked output folder and did its job on real folders"
