#!/usr/bin/env bash
# The third part of the harness self-test (step 1 of stage curl-dev, after harness-selftest.sh and
# plumbing-selftest.sh): the plants of round 4 of section 803 of APIL-25 (the reviewer's findings A02, A05, A10, T07 and
# QA4-F1; the reviewer's own artifacts are in guards/) and of the finding TL5-1 of the TL review of 76e7318 (the life of
# a case: begin while a case is open, finish in a subshell, finish without begin, a run error in a subshell, QA's N1).
# They concern lib.sh: which response a header belongs to, what a case does after finish(), an answer with a NUL byte,
# the scratch folder of init_suite and the temp folders of the self-tests. Each plant has a control that must pass.
# Exit status 1 when any plant was not refused or any control was refused.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/selftest-lib.sh
source "$here/selftest-lib.sh"
own_tmp

# A02: a response of curl -D can be several blocks (an interim 1xx answer, then the final one); only the final block
# says what the final status's headers are.
interim_case() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_HEADERS=$'HTTP/1.1 103 Early Hints\r\n'"$1"$'\r\n\r\nHTTP/1.1 405 Method Not Allowed\r\n'"$2"$'\r\n\r\n'
  begin R1 N UC-001.AC1 a02
  api DELETE /api/v1/items
  expect_status 405
  expect_header allow 'GET, POST'
  finish
}

case_interim_allow() { interim_case 'Allow: GET, POST' 'Content-Length: 0'; }
case_final_allow() { interim_case 'Link: </x>' 'Allow: GET, POST'; }
case_interim_wrong_allow() { interim_case 'Allow: GETX' 'Allow: GET, POST'; }

# A05: what a case does after finish() is lost (its verdict is written), so it is a run error. t_late <name> <case
# function>: run_cases through that case; the message names the lost action and the counter counts it.
t_late() {
  local out
  out="$( (fresh_owned; run_cases "$2"; run_report) 2>&1)"
  verdict "$1" "$out" 'after finish'
  verdict "$1 (it counts as a run error)" "$out" 'errors=0' absent
}

late_case() {
  begin R1 P UC-002.S1 a05
  api GET /api/v1/items
  expect_status 200
  finish
  "$@"
}

case_late_failure() { late_case expect_status 500; }
case_late_passing_assertion() { late_case expect_status 200; }
case_late_request() { late_case api GET /api/v1/items; }
case_late_send() { late_case send GET /api/v1/items; }
case_late_fail() { late_case fail 'late'; }
case_late_subshell_fail() { late_case eval '(fail late)'; }
case_nothing_late() { late_case true; }

# QA4-F1: the answer to one request holds a NUL byte (bash cannot keep one: the harness must say so, not drop it).
case_nul_answer() {
  FAKE_NUL_ON="DELETE /api/v1/items"
  begin R1 N UC-001.AC1 qa4-f1
  api DELETE /api/v1/items
  expect_status 200
  finish
}

case_no_nul_answer() {
  begin R1 N UC-001.AC1 control
  api DELETE /api/v1/items
  expect_status 200
  finish
}

header_tests() {
  t_one 'A02 a header of an interim 103 answer is not a header of the final 405' 'header allow is absent' \
    case_interim_allow
  t_case 'A02 control: the header in the final block is read' 'PASS R1 N' present case_final_allow
  t_case 'A02 control: a wrong value in an interim block does not fail the final one' 'PASS R1 N' present \
    case_interim_wrong_allow
}

lifecycle_tests() {
  t_late 'A05 a failed assertion after finish is a run error' case_late_failure
  t_late 'A05 a passing assertion after finish is a run error too' case_late_passing_assertion
  t_late 'A05 a request after finish is a run error' case_late_request
  t_late 'A05 a preparation request after finish is a run error' case_late_send
  t_late 'A05 a failure recorded after finish is a run error' case_late_fail
  t_late 'A05 a failure recorded in a subshell after finish is a run error' case_late_subshell_fail
  verdict 'A05 control: nothing after finish is no run error' \
    "$( (fresh_owned; run_cases case_nothing_late; run_report) 2>&1)" 'errors=0 lines=1'
}

nul_tests() {
  t_one 'QA4-F1 an answer with a NUL byte fails the case' 'holds a NUL byte' case_nul_answer
  t_case 'control: an answer without a NUL byte passes' 'PASS R1 N' present case_no_nul_answer
}

# T07: init_suite must not go on without its scratch folder.
init_without_scratch() {
  local d
  d="$(mktemp -d)"
  (
    mktemp() { return 1; }
    init_suite "$d"
    echo "status=$?"
  ) 2>&1
}

# A10: a self-test case leaves no folder behind in TMPDIR.
leftovers() {
  local scratch
  scratch="$(mktemp -d)"
  TMPDIR="$scratch" t_case 'leak probe' 'PASS R1 P' present case_control > /dev/null
  echo "leftovers=$(find "$scratch" -mindepth 1 | wc -l | tr -d ' ')"
  rm -rf "$scratch"
}

temp_tests() {
  verdict 'T07 init_suite fails when it cannot make its scratch folder' "$(init_without_scratch)" 'status=1'
  verdict 'T07 and says which folder it could not make' "$(init_without_scratch)" 'cannot make the scratch folder'
  verdict 'A10 a self-test case leaves no temporary folder behind' "$(leftovers)" leftovers=0
}

case_control() {
  begin R1 P UC-002.S1 control
  api GET /api/v1/items
  expect_status 200
  finish
}

# TL5-1: the life of a case. t_life <name> <needle> <case function...>: run_cases through the functions; the needle is
# the message of the run error, and the run must count an error (errors=0 would be a silent run).
life_report() {
  run_report
  suite_status 0 && echo "suite=green" || echo "suite=red"
}

t_life() {
  local out
  out="$( (fresh_owned; run_cases "${@:3}"; life_report) 2>&1)"
  verdict "$1" "$out" "$2"
  verdict "$1 (it counts as a run error)" "$out" 'errors=0' absent
  verdict "$1 (the suite is red)" "$out" 'suite=red'
}

# (a) begin while a case is open: the failed checks of the first case would be lost; it is a run error.
case_begin_twice() {
  begin R1 P UC-002.S1 first
  api GET /api/v1/items
  expect_status 500
  begin R1 P UC-002.S1 second
  api GET /api/v1/items
  expect_status 200
  finish
}

case_failing_case() {
  begin R1 P UC-002.S1 control
  api GET /api/v1/items
  expect_status 500
  finish
}

# a case function that opens a case and does not end it
case_left_open() {
  case_control
  begin R1 P UC-002.S1 left open
}

# (b) finish in $(...) closes the case in the parent too, and says it ran in a subshell.
case_finish_in_subshell() {
  begin R1 P UC-002.S1 b
  api GET /api/v1/items
  expect_status 200
  : "$(finish)"
}

case_finish_in_subshell_late() {
  case_finish_in_subshell
  expect_status 500
}

# begin in $(...) would keep the data of the case in the subshell only: a run error too.
case_begin_in_subshell() { : "$(begin R1 P UC-002.S1 b)"; }

# (c) finish without begin writes nothing (it used to write the previous case again), and neither does a second finish.
case_bare_finish() { finish; }
case_finish_twice() {
  case_control
  finish
}

# (d) a run error in a subshell is counted: ( ... ) and $(...).
case_error_in_subshell() {
  begin R1 P UC-002.S1 d
  api GET /api/v1/items
  expect_status 200
  (run_error "in parentheses")
  : "$(run_error 'in a substitution')"
  finish
}

# N1 of QA: the preparation request of the next case comes before its begin; it is no error of the previous case.
case_prepared_first() {
  send GET /api/v1/items
  begin R1 P UC-002.S1 prepared first
  api GET /api/v1/items
  expect_status 200
  finish
}

# A run error in a subshell while the documents are read (outside any case) is counted by outside_case_failures.
outside_error() {
  (run_error "outside a case")
  outside_case_failures
  echo "errors=$RUN_ERRORS"
}

case_tests() {
  t_life 'TL5-1 a begin while a case is open is a run error' 'is still open' case_begin_twice
  t_life 'TL5-1 a case that opens a case and does not end it is a run error' 'left its case open' case_left_open
  t_life 'TL5-1 a finish in a subshell is a run error' 'finish() in a subshell' case_finish_in_subshell
  t_life 'TL5-1 a begin in a subshell is a run error' 'begin() in a subshell' case_begin_in_subshell
  t_life 'TL5-1 an assertion after a finish in a subshell is a run error' 'after finish' case_finish_in_subshell_late
  t_life 'TL5-1 a finish without begin is a run error' 'without an open case' case_control case_bare_finish
  t_life 'TL5-1 both run errors of a subshell are counted' 'errors=2 lines=1' case_error_in_subshell
  t_life 'TL5-1 a second finish of a case is a run error' 'without an open case' case_finish_twice
  verdict 'TL5-1 a finish without begin writes no line' \
    "$( (fresh_owned; run_cases case_control case_bare_finish; life_report) 2>&1)" 'lines=1'
  verdict 'TL5-1 a run error in a subshell is counted outside a case too' \
    "$( (fresh_owned; outside_error) 2>&1)" 'errors=1'
  verdict 'TL5-1 control: a failed case with its begin and finish is a FAIL line and no run error' \
    "$( (fresh_owned; run_cases case_failing_case; life_report) 2>&1)" 'errors=0 lines=1'
  verdict 'TL5-1 control: the failed case is reported as FAIL' \
    "$( (fresh_owned; run_cases case_failing_case) 2>&1)" 'FAIL R1 P'
  verdict 'TL5-1 control: two cases one after the other are no error' \
    "$( (fresh_owned; run_cases case_control case_control2; life_report) 2>&1)" 'errors=0 lines=2'
  verdict 'N1 (QA) a preparation request before the begin of the next case is no run error' \
    "$( (fresh_owned; run_cases case_control case_prepared_first; life_report) 2>&1)" 'errors=0 lines=2'
}

case_control2() { case_control; }

header_tests
lifecycle_tests
case_tests
nul_tests
temp_tests
selftest_finish "round-4 self-test"
