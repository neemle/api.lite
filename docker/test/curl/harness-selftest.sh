#!/usr/bin/env bash
# The self-test of the stage-3 curl harness (docker/test/curl/lib.sh and proc.sh), step 1 of stage curl-dev, before any
# demo exists. The harness decides whether the stage may be green, so each way it could be fooled is planted here, with
# a fake curl and a fake /proc, and must be refused:
#   B01 a case that asserts nothing          B02 a transport failure taken for a refusal
#   B03 another process owns the port        B04 an HTTP error taken for "ready"
#   B05 a missing case function              B06 a case function that logs no line   B07 one that logs two
#   B08 a store that cannot be read          B09 an empty or foreign JSON-RPC answer, D01 the wrong id
#   B10 a request whose status nobody checks B11 a snapshot that is no good answer   B12 a header with a bad suffix
# Every plant has a control that must pass, so a harness that refuses everything is caught as well. Exit status 1 when
# any plant was not refused or any control was refused.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/lib.sh
source "$here/lib.sh"
# shellcheck source=docker/test/curl/proc.sh
source "$here/proc.sh"

FAKE_STATUS=200
FAKE_BODY=''
FAKE_HEADERS=''
FAKE_FAIL=0

# curl: the fake. It writes FAKE_BODY and FAKE_HEADERS where -o and -D point, prints FAKE_STATUS for -w, fails like a
# timeout with FAKE_FAIL=1 and like -f with an HTTP error status.
curl() {
  local out="" hdr="" fflag=no wflag=no
  while [ "$#" -gt 0 ]; do
    case "$1" in
      -o) out="$2"; shift ;;
      -D) hdr="$2"; shift ;;
      -w) wflag=yes; shift ;;
      -sf) fflag=yes ;;
      --max-time | -X | -H | -d | --data-binary) shift ;;
    esac
    shift
  done
  if [ "$FAKE_FAIL" = 1 ]; then
    echo 'Operation timed out' >&2
    [ "$wflag" = no ] || echo 000
    return 28
  fi
  [ -z "$out" ] || [ "$out" = /dev/null ] || printf '%s' "$FAKE_BODY" > "$out"
  [ -z "$hdr" ] || printf '%s\n' "$FAKE_HEADERS" > "$hdr"
  [ "$wflag" = no ] || printf '%s' "$FAKE_STATUS"
  if [ "$fflag" = yes ] && [ "$FAKE_STATUS" -ge 400 ]; then return 22; fi
  return 0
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

# fresh: a clean harness state with a fake store that answers 200 with an empty list.
fresh() {
  RESULTS="$(mktemp -d)"
  init_suite "$RESULTS"
  FAKE_STATUS=200
  FAKE_BODY='{"items":[]}'
  FAKE_HEADERS=''
  FAKE_FAIL=0
}

# t_case <name> <verdict needle> <absent?> <case body words...>: runs the function named by the rest in a subshell and
# checks its output.
t_case() {
  local name="$1" needle="$2" mode="$3" out
  shift 3
  out="$( (fresh; "$@") 2>&1)"
  verdict "$name" "$out" "$needle" "$mode"
}

case_control() {
  begin R1 P UC-002.S1 control
  api GET /api/v1/items
  expect_status 200
  expect_body '{"items":[]}'
  finish
}

case_no_assertion() {
  FAKE_STATUS=500
  begin R1 P UC-002.S1 b01
  api GET /api/v1/items
  finish
}

case_transport_failure() {
  FAKE_FAIL=1
  begin R1 S UC-002.S1 b02
  api GET /api/v1/items
  expect_not_success
  finish
}

case_unchecked_status() {
  begin R1 P UC-002.S1 b10
  api GET /api/v1/items
  expect_body '{"items":[]}'
  finish
}

case_second_unchecked() {
  begin R1 P UC-002.S1 b10b
  api GET /api/v1/items
  api GET /api/v1/items
  expect_status 200
  finish
}

case_empty_rpc_answer() {
  FAKE_BODY=''
  begin R9 P UC-008.S2 b09
  rpc 1 ping '{}'
  expect_tool_ok
  finish
}

case_wrong_rpc_id() {
  FAKE_BODY='{"jsonrpc":"2.0","id":9,"result":{}}'
  begin R9 P UC-008.S2 d01
  rpc 1 ping '{}'
  expect_tool_ok
  finish
}

case_good_rpc_answer() {
  FAKE_BODY='{"jsonrpc":"2.0","id":1,"result":{}}'
  begin R9 P UC-008.S2 control
  rpc 1 ping '{}'
  expect_tool_ok
  finish
}

case_header_suffix() {
  FAKE_HEADERS='Allow: GETX'
  begin R1 N UC-001.AC1 b12
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow GET
  finish
}

case_header_good() {
  FAKE_HEADERS='Allow: GET, POST'
  begin R1 N UC-001.AC1 control
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow 'GET, POST'
  finish
}

case_unreadable_store() {
  FAKE_STATUS=500
  begin R1 N UC-001.AC1 b08
  api DELETE /api/v1/items
  expect_status 500
  expect_store_unchanged '{"items":[]}'
  finish
}

case_store_changed() {
  begin R1 N UC-001.AC1 c05
  store_state
  local before="$STORE"
  FAKE_BODY='{"items":[{"id":"x"}]}'
  api DELETE /api/v1/items
  expect_status 200
  expect_store_unchanged "$before"
  finish
}

case_store_same() {
  begin R1 N UC-001.AC1 control
  store_state
  local before="$STORE"
  api DELETE /api/v1/items
  expect_status 200
  expect_store_unchanged "$before"
  finish
}

case_silent() { begin R1 P UC-002.S1 b06; }

case_twice() {
  case_control
  finish
}

run_nothing() { run_cases no_such_case_function; }
run_silent() { run_cases case_silent; }
run_twice() { run_cases case_twice; }
run_good() { run_cases case_control; echo "errors=$RUN_ERRORS"; }

harness_tests() {
  t_case 'control: a checked case passes' 'PASS R1 P' present case_control
  t_case 'B01 a case that asserts nothing fails' 'made no assertion' present case_no_assertion
  t_case 'B02 a transport failure is no refusal' "refusal status of 3xx, 4xx or 5xx" present case_transport_failure
  t_case 'B10 an unchecked status fails the case' 'was checked by no assertion' present case_unchecked_status
  t_case 'B10 the first of two requests unchecked fails' 'was checked by no assertion' present case_second_unchecked
  t_case 'B09 an empty JSON-RPC answer is no tool result' 'FAIL R9 P' present case_empty_rpc_answer
  t_case 'D01 an answer with another id is refused' "lacks '\"id\":1,'" present case_wrong_rpc_id
  t_case 'control: a good JSON-RPC answer passes' 'PASS R9 P' present case_good_rpc_answer
  t_case 'B12 a header with a bad suffix is refused' 'FAIL R1 N' present case_header_suffix
  t_case 'control: a good header passes' 'PASS R1 N' present case_header_good
  t_case 'B08 an unreadable store fails the case' 'the store could not be read' present case_unreadable_store
  t_case 'C05 a store that changed fails the case' 'the store changed' present case_store_changed
  t_case 'control: an unchanged store passes' 'PASS R1 N' present case_store_same
  t_case 'B05 a missing case function is a run error' 'no_such_case_function is not a function' present run_nothing
  t_case 'B06 a case that logs no line is a run error' 'appended 0 line(s)' present run_silent
  t_case 'B07 a case that logs two lines is a run error' 'appended 2 line(s)' present run_twice
  t_case 'control: one logged case is no run error' 'errors=0' present run_good
}

# proc_fixture <folder> <pid> <listener inode> <fd inode> <state>: a fake /proc with one socket on the demo's port that
# <pid> holds under the inode <fd inode>.
proc_fixture() {
  mkdir -p "$1/net" "$1/$2/fd"
  printf '%s\n' '  sl  local_address rem_address   st' > "$1/net/tcp"
  printf '   0: 0100007F:%04X 00000000:0000 %s 00000000:00000000 00:00000000 00000000 1000 0 %s 1\n' \
    "$(port_of "$BASE")" "$5" "$3" >> "$1/net/tcp"
  ln -sfn "socket:[$4]" "$1/$2/fd/3"
}

t_owns_port() {
  local d out
  d="$(mktemp -d)"
  proc_fixture "$d" 4242 111 111 0A
  owns_port 4242 "$(port_of "$BASE")" "$d" && out="owner=yes" || out="owner=no"
  verdict 'B03 the process that holds the listening socket owns the port' "$out" owner=yes
  proc_fixture "$d" 4242 111 999 0A
  owns_port 4242 "$(port_of "$BASE")" "$d" && out="owner=yes" || out="owner=no"
  verdict 'B03 a process that holds another socket does not own the port' "$out" owner=no
  proc_fixture "$d" 4242 111 111 01
  owns_port 4242 "$(port_of "$BASE")" "$d" && out="owner=yes" || out="owner=no"
  verdict 'B03 a socket that does not listen is no owner' "$out" owner=no
}

# ready <folder>: wait_ready for this very process (alive) within 2 s against that fake /proc.
ready() { wait_ready "$$" 2 "$1" > /dev/null && echo ready=yes || echo ready=no; }

t_wait_ready() {
  local d out
  d="$(mktemp -d)"
  fresh
  proc_fixture "$d" "$$" 111 111 0A
  verdict 'control: an answering owner is ready' "$(ready "$d")" ready=yes
  proc_fixture "$d" "$$" 111 999 0A
  verdict 'B03 an answer from a process that is not the owner is not ready' "$(ready "$d")" ready=no
  proc_fixture "$d" "$$" 111 111 0A
  FAKE_STATUS=500
  verdict 'B04 an HTTP error is not ready' "$(ready "$d")" ready=no
  FAKE_STATUS=200
  FAKE_FAIL=1
  verdict 'a process that answers nothing is not ready' "$(ready "$d")" ready=no
}

t_port_busy() {
  fresh
  FAKE_STATUS=404
  answers_http && out="busy=yes" || out="busy=no"
  verdict 'B03 any answer on the port, even a 404, means the port is taken' "$out" busy=yes
  FAKE_FAIL=1
  answers_http && out="busy=yes" || out="busy=no"
  verdict 'control: nothing answering means the port is free' "$out" busy=no
}

# snap <status> <body> <prefix>: require_snapshot on that answer.
snap() {
  STATUS="$1"
  BODY="$2"
  require_snapshot "$3" > /dev/null && echo snapshot=ok || echo snapshot=refused
}

t_snapshot() {
  verdict 'control: a 200 document is a snapshot' "$(snap 200 '{"openapi":"3.0.3"}' '{"openapi"')" snapshot=ok
  verdict 'B11 a 500 answer is no snapshot' "$(snap 500 '{"openapi":"3.0.3"}' '{"openapi"')" snapshot=refused
  verdict 'B11 a 200 answer of another shape is no snapshot' "$(snap 200 '{"error":"x"}' '{"openapi"')" snapshot=refused
  verdict 'B11 a 200 answer cut off is no snapshot' "$(snap 200 '{"openapi":"3.0.3"' '{"openapi"')" snapshot=refused
}

harness_tests
t_owns_port
t_wait_ready
t_port_busy
t_snapshot
if [ "$FAILED_TESTS" -gt 0 ]; then
  echo "harness self-test: FAILED ($FAILED_TESTS plant(s) not refused or control(s) refused)"
  exit 1
fi
echo "harness self-test: PASS every planted weakness was refused and every control passed"
