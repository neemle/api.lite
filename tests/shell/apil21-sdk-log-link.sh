#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 1, F1 (reviewer-proposed, first placed unchanged), strengthened in round 2 (F5, F10):
# a step log, or a shell-test log written by `stage.sh log`, that is a symbolic link is refused with exit 2 and the
# refusal text, nothing is written through it, and the command it guards is never started.
set -euo pipefail
[ "$EUID" -ne 0 ] || exit 2

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

mkdir -p "$fixture/repo/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" \
  "$fixture/repo/docker/test/"
stage="$fixture/repo/docker/test/stage.sh"
results="$fixture/repo/.dev-temp/test-results/unit"

export APIL21_DOTNET_CALLED="$fixture/dotnet-called"
dotnet() { printf 'called\n' >> "$APIL21_DOTNET_CALLED"; printf 'fake dotnet output\n'; }
export -f dotnet

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# expect_refusal <label> <log file name>, then the command: it must exit 2 with the link refusal, leave "outside"
# as it was, and not start dotnet.
expect_refusal() {
  local label="$1" name="$2" status=0
  shift 2
  bash "$stage" prepare unit > /dev/null
  printf 'must survive\n' > "$fixture/outside"
  ln -s "$fixture/outside" "$results/$name"
  : > "$APIL21_DOTNET_CALLED"
  printf 'line\n' | bash "$stage" "$@" > "$fixture/out.log" 2>&1 || status=$?
  [ "$status" -eq 2 ] || fail "$label: exit $status, not 2: $(cat "$fixture/out.log")"
  grep -qF "stage.sh: refused: unit/$name is a symbolic link" "$fixture/out.log" \
    || fail "$label: no link refusal: $(cat "$fixture/out.log")"
  [ "$(cat "$fixture/outside")" = 'must survive' ] || fail "$label: the link's target was written"
  [ ! -s "$APIL21_DOTNET_CALLED" ] || fail "$label: dotnet was started"
}

expect_refusal "sdk" sdk-info.log sdk unit
expect_refusal "log" shell-x.log log unit shell-x

# The same commands on real files still do their job.
bash "$stage" prepare unit > /dev/null
bash "$stage" sdk unit > /dev/null 2>&1 || fail "sdk failed on a real log"
grep -q 'fake dotnet output' "$results/sdk-info.log" || fail "sdk wrote no log"
printf 'logged\n' | bash "$stage" log unit shell-x > /dev/null 2>&1 || fail "log failed on a real log"
grep -qx 'logged' "$results/shell-x.log" || fail "log wrote no log"

[ "$failures" -eq 0 ]
echo "PASS apil21-sdk-log-link: a linked log is refused by sdk and by log, and nothing is written through it"
