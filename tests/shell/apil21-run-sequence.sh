#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 2, F12.
# The docker calls of run.sh are exactly the ones a stage needs, in order: the image build, then per stage prepare, sdk,
# the shell tests (unit only) and run. A run.sh that skips the build, a prepare, the sdk report or the stage itself, or
# starts a shell test that is not on disk, or leaves one out, fails here. The shell tests of a stage run as a pipeline,
# so their own calls may interleave and are compared as a set, between sdk and run.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
# shellcheck source=tests/shell/lib/apil21-fake-docker.bash
source "$repo/tests/shell/lib/apil21-fake-docker.bash"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

make_repo "$fixture" worktree
fixture_repo="$made_repo"

stage_call() {
  printf 'compose\trun --rm tests bash docker/test/stage.sh %s\n' "$1"
}

# The calls outside the shell tests' pipelines, in order, without the image column.
sequence_of() {
  awk -F '\t' '$1 == "info" {print "info"}
    $1 == "compose" && $3 !~ /stage[.]sh log / {print $1 "\t" $3}' "$APIL21_RECORD"
}

# the_shell_tests: what the unit stage must start, from the folder itself: every tests/shell/*.sh, once.
the_shell_tests() {
  local file name
  for file in "$repo"/tests/shell/*.sh; do
    name="$(basename "$file" .sh)"
    printf 'run\t/src/tests/shell/%s.sh\n' "$name"
    printf 'compose\trun --rm -T tests bash docker/test/stage.sh log unit shell-%s\n' "$name"
  done
}

# first_line_of <kind-pattern>: the line number of the first record that matches the awk condition given.
line_of() {
  awk -F '\t' "$1 {print NR; exit}" "$APIL21_RECORD"
}

check_run() {
  local target="$1" expected="$2" status=0
  run_sh "$fixture_repo" unset "$target" || status=$?
  [ "$status" -eq 0 ] || { fail "$target: run.sh exited $status: $(tail -n 3 "$fixture/run.log")"; return 0; }
  local got
  got="$(sequence_of)"
  [ "$got" = "$expected" ] || fail "$target: calls were
$got
expected
$expected"
}

unit_calls="$(printf 'info\ncompose\tbuild --quiet tests\n%s\n%s\n%s' \
  "$(stage_call 'prepare unit')" "$(stage_call 'sdk unit')" "$(stage_call 'run unit')")"
integration_calls="$(printf 'info\ncompose\tbuild --quiet tests\n%s\n%s\n%s' \
  "$(stage_call 'prepare integration')" "$(stage_call 'sdk integration')" "$(stage_call 'run integration')")"
implemented_calls="$(printf 'info\ncompose\tbuild --quiet tests\n%s\n%s\n%s\n%s\n%s\n%s\n%s\n%s\n%s\n%s' \
  "$(stage_call 'clean unit integration curl-dev')" "$(stage_call 'prepare unit')" "$(stage_call 'sdk unit')" \
  "$(stage_call 'run unit')" "$(stage_call 'prepare integration')" "$(stage_call 'sdk integration')" \
  "$(stage_call 'run integration')" "$(stage_call 'prepare curl-dev')" "$(stage_call 'sdk curl-dev')" \
  "$(stage_call 'run curl-dev')")"

check_run unit "$unit_calls"
# The shell tests of the unit stage: exactly the files of tests/shell, each started and logged once, after sdk and
# before run.
shell_got="$(awk -F '\t' '$1 == "run" {print $1 "\t" $3} $1 == "compose" && $3 ~ /stage[.]sh log / {print $1 "\t" $3}' \
  "$APIL21_RECORD" | sort)"
shell_want="$(the_shell_tests | sort)"
[ "$shell_got" = "$shell_want" ] || fail "unit: shell tests started were
$shell_got
expected
$shell_want"
sdk_line="$(line_of '$1 == "compose" && $3 ~ /stage[.]sh sdk unit$/')"
run_line="$(line_of '$1 == "compose" && $3 ~ /stage[.]sh run unit$/')"
first_shell="$(line_of '$1 == "run" || ($1 == "compose" && $3 ~ /stage[.]sh log /)')"
last_shell="$(awk -F '\t' '$1 == "run" || ($1 == "compose" && $3 ~ /stage[.]sh log /) {n = NR} END {print n}' \
  "$APIL21_RECORD")"
if [ -z "$sdk_line" ] || [ -z "$first_shell" ] || [ "$sdk_line" -gt "$first_shell" ]; then
  fail "unit: sdk was not asked for before the first shell test"
fi
if [ -z "$run_line" ] || [ -z "$last_shell" ] || [ "$last_shell" -gt "$run_line" ]; then
  fail "unit: a shell test was started after the stage itself"
fi

check_run integration "$integration_calls"
[ -z "$(awk -F '\t' '$1 == "run"' "$APIL21_RECORD")" ] || fail "integration: a shell test was started"
check_run implemented "$implemented_calls"

[ "$failures" -eq 0 ]
echo "PASS apil21-run-sequence: run.sh starts the build, prepare, sdk, the shell tests and run in order"
