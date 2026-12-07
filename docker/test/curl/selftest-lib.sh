#!/usr/bin/env bash
# The common part of the harness self-tests (harness-selftest.sh and plumbing-selftest.sh): the fake curl, the report of
# a plant and the clean state it starts from. Sourced; it runs nothing by itself.
#   - curl is a function: it answers per request ("METHOD /path" -> status and body), can fail like a timeout or like a
#     transfer that broke off after the status was read (FAKE_EXIT), can run a command while it serves a request
#     (FAKE_ON_CURL) and can change what the store answers after one named request, so that a refusal that changes the
#     store can be planted;
#   - verdict records one planted weakness that was refused (ok) or not (FAIL); selftest_finish ends a run with status 1
#     when any plant was not refused or any control was refused.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/lib.sh
source "$here/lib.sh"
# shellcheck source=docker/test/curl/proc.sh
source "$here/proc.sh"

declare -A FAKE_S FAKE_B
FAKE_STATUS=200
FAKE_BODY=''
FAKE_HEADERS=''
FAKE_FAIL=0
FAKE_EXIT=0
FAKE_ON_CURL=""
FAKE_STATE=""
FAKE_MUTATE_ON=""
FAKE_NUL_ON=""
PICK_STATUS=""
PICK_BODY=""
PICK_NUL=no

# fake_pick <method> <path>: the answer for that request. FAKE_S and FAKE_B hold "METHOD /path" -> status and body,
# FAKE_STATUS and FAKE_BODY the rest. After the request named by FAKE_MUTATE_ON, the bodies "MUT METHOD /path" apply.
# The answer to the request named by FAKE_NUL_ON ends in a NUL byte (PICK_NUL), which a bash variable cannot hold.
fake_pick() {
  local key="$1 $2" bkey
  bkey="$key"
  [ ! -f "$FAKE_STATE/mutated" ] || bkey="MUT $key"
  PICK_STATUS="${FAKE_S[$key]:-$FAKE_STATUS}"
  PICK_BODY="${FAKE_B[$bkey]-${FAKE_B[$key]-$FAKE_BODY}}"
  [ "$key" != "$FAKE_MUTATE_ON" ] || touch "$FAKE_STATE/mutated"
  PICK_NUL=no
  [ "$key" != "$FAKE_NUL_ON" ] || PICK_NUL=yes
}

# fake_args <the arguments of one curl call>: what the call asked for, into FK_OUT (-o), FK_HDR (-D), FK_METHOD (-X),
# FK_URL, and FK_WFLAG and FK_FFLAG (-w, -sf).
fake_args() {
  FK_OUT="" FK_HDR="" FK_FFLAG=no FK_WFLAG=no FK_METHOD=GET FK_URL=""
  while [ "$#" -gt 0 ]; do
    case "$1" in
      -o) FK_OUT="$2"; shift ;;
      -D) FK_HDR="$2"; shift ;;
      -X) FK_METHOD="$2"; shift ;;
      -w) FK_WFLAG=yes; shift ;;
      -sf) FK_FFLAG=yes ;;
      --max-time | -H | -d | --data-binary) shift ;;
      -*) ;;
      *) FK_URL="$1" ;;
    esac
    shift
  done
}

# curl: the fake. It writes the body and the headers where -o and -D point, prints the status for -w, fails like a
# timeout with FAKE_FAIL=1, ends with the status FAKE_EXIT after the answer was written (a transfer that broke off),
# runs FAKE_ON_CURL while it serves a request and fails like -f with an HTTP error status.
curl() {
  local path
  fake_args "$@"
  if [ "$FAKE_FAIL" = 1 ]; then
    echo 'Operation timed out' >&2
    [ "$FK_WFLAG" = no ] || echo 000
    return 28
  fi
  path="${FK_URL#"$BASE"}"
  [ -z "$FAKE_ON_CURL" ] || eval "$FAKE_ON_CURL"
  fake_pick "$FK_METHOD" "${path%%\?*}"
  [ -z "$FK_OUT" ] || [ "$FK_OUT" = /dev/null ] || printf '%s' "$PICK_BODY" > "$FK_OUT"
  [ "$PICK_NUL" = no ] || [ -z "$FK_OUT" ] || printf '\0' >> "$FK_OUT"
  [ -z "$FK_HDR" ] || printf '%s\n' "$FAKE_HEADERS" > "$FK_HDR"
  [ "$FK_WFLAG" = no ] || printf '%s' "$PICK_STATUS"
  if [ "$FK_FFLAG" = yes ] && [ "$PICK_STATUS" -ge 400 ]; then return 22; fi
  return "$FAKE_EXIT"
}

FAILED_TESTS=0

# verdict <test name> <output> <needle that must be in it> [absent: the needle must NOT be in it]
verdict() {
  local holds=no wanted=present
  [[ "$2" != *"$3"* ]] || holds=yes
  [ "${4:-}" != absent ] || wanted=absent
  if { [ "$holds" = yes ] && [ "$wanted" = present ]; } || { [ "$holds" = no ] && [ "$wanted" = absent ]; }; then
    echo "ok   $1"
  else
    echo "FAIL $1: needle '$3' must be $wanted; output: ${2:0:400}"
    FAILED_TESTS=$((FAILED_TESTS + 1))
  fi
}

# fresh: a clean harness state; the fake store answers 200 with no item and no field.
fresh() {
  RESULTS="$(mktemp -d)" || exit 2
  init_suite "$RESULTS" || exit 2
  FAKE_STATE="$(mktemp -d)" || exit 2
  FAKE_STATUS=200
  FAKE_BODY='{"items":[]}'
  FAKE_HEADERS=''
  FAKE_FAIL=0
  FAKE_EXIT=0
  FAKE_ON_CURL=''
  FAKE_MUTATE_ON=''
  FAKE_NUL_ON=''
  FAKE_S=()
  FAKE_B=()
  FAKE_B["GET /api/v1/items"]='{"items":[]}'
  FAKE_B["GET /api/v1/fields"]='{"fields":[]}'
}

# own_tmp: a scratch folder of its own for everything this run of a self-test makes (TMPDIR), removed when it ends, so
# that a self-test leaves nothing behind (A10). Called by the self-test files, not by this library.
own_tmp() {
  TMPDIR="$(mktemp -d)" || exit 2
  export TMPDIR
  trap 'rm -rf -- "$TMPDIR"' EXIT
}

# fresh_owned: fresh, for a subshell (the plants run in $( ( ... ) )): what fresh made is removed when it ends.
fresh_owned() {
  fresh
  trap 'rm -rf -- "$RESULTS" "$WORK" "$FAKE_STATE"' EXIT
}

# t_case <name> <verdict needle> <absent?> <case function...>: runs the function in a subshell and checks its output.
t_case() {
  local name="$1" needle="$2" mode="$3" out
  shift 3
  out="$( (fresh_owned; "$@") 2>&1)"
  verdict "$name" "$out" "$needle" "$mode"
}

# t_one <name> <needle> <case function...>: the case must print exactly one FAIL verdict and no PASS verdict (R3-29: a
# needle alone would be satisfied by text of a case that passed), with that message, and with no other failure (F32).
t_one() {
  local name="$1" needle="$2" out lines fails passes
  shift 2
  out="$( (fresh_owned; "$@") 2>&1)"
  lines="$(grep -c '^    - ' <<< "$out")"
  fails="$(grep -c '^FAIL R' <<< "$out")"
  passes="$(grep -c '^PASS R' <<< "$out")"
  verdict "$name" "$out" "$needle" present
  verdict "$name: it fails for that reason only" "failures=$lines;" "failures=1;" present
  verdict "$name: the case printed FAIL and no PASS" "fail=$fails pass=$passes;" "fail=1 pass=0;" present
}

# counted <listing>: what item_count says about that answer of GET /api/v1/items, and how many failures it recorded.
counted() {
  (
    fresh_owned
    FAKE_B["GET /api/v1/items"]="$1"
    begin R1 P UC-002.S1 count
    echo "count=$(item_count)"
    collect_subshell_fails
    echo "fails=${#CASE_FAILS[@]}"
  ) 2>&1
}

# run_report: the verdict lines of run_cases and the counter.
run_report() { echo "errors=$RUN_ERRORS lines=$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"; }

# t_run <name> <function> <message> <errors>: run_cases through that function: the message, and the counter.
t_run() {
  local out
  out="$( (fresh_owned; "$2") 2>&1)"
  verdict "$1" "$out" "$3"
  verdict "$1 (it counts as a run error)" "$out" "$4"
}

# selftest_finish <label>: the end of a self-test run.
selftest_finish() {
  if [ "$FAILED_TESTS" -gt 0 ]; then
    echo "$1: FAILED ($FAILED_TESTS plant(s) not refused or control(s) refused)"
    exit 1
  fi
  echo "$1: PASS every planted weakness was refused and every control passed"
}
