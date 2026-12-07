#!/usr/bin/env bash
# The third part of the harness self-test (step 1 of stage curl-dev, after harness-selftest.sh and
# plumbing-selftest.sh): the plants of round 4 of section 803 of APIL-25 (the reviewer's findings A02, A05, A10, T07 and
# QA4-F1; the reviewer's own artifacts are in guards/) and of the findings TL5-1 of the TL review of 76e7318 (the
# life of a case: begin while a case is open, finish in a subshell, finish without begin, a run error in a subshell,
# QA's N1) and TL6-1 to TL6-10 of the TL review of 4d1d756 (a peek after finish, a failure recorded before begin, late
# failures of a subshell counted one by one and once, a state or a journal that cannot be read, pending run errors at
# the end; the reviewer's own blocks of round 6 are in guards/).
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

# TL6-1: a peek after finish is lost like any request. A helper that delegates (send reads the store with peek) is
# ONE run error, and what a case reads while it is open is no error.
case_late_peek() { late_case state_of /api/v1/items; }
case_peek_open() {
  begin R1 P UC-002.S1 peeks
  api GET /api/v1/items
  expect_status 200
  state_of /api/v1/items
  : "$(item_count)"
  finish
}

# TL6-2: a failure recorded before begin (a preparation that failed) belongs to the case that follows: not dropped.
case_prepared_in_failure() {
  fail 'preparation failed'
  case_control
}
case_prepared_in_subshell_failure() {
  (fail 'preparation failed in a subshell')
  case_control
}
prepared_failure() {
  fail 'preparation failed'
  outside_case_failures > /dev/null
}

# TL6-3 and TL6-4: each late failure of a subshell is one run error, counted once (the journal is consumed).
case_two_late_failures() {
  case_control
  (fail 'one'; fail 'two')
}
case_one_late_failure() {
  case_control
  (fail 'late')
}

# TL6-5: one run_error is one count, whatever its text. The journals hold one line a record.
case_error_with_newline() {
  case_control
  (run_error $'a\nb')
  (fail $'c\nd')
}

# TL6-6: a state of the case that is missing, unreadable or invalid is a run error where it is read.
case_state_garbage() {
  case_control
  printf 'bogus\n' > "$WORK/case-state"
  expect_status 200
}
case_state_gone_at_end() {
  case_control
  rm -f "$WORK/case-state"
}

# TL6-7: a journal that cannot be read is a run error and keeps what it holds (chmod needs a user who is not root).
case_fails_journal_locked() {
  begin R1 P UC-002.S1 locked
  api GET /api/v1/items
  expect_status 200
  chmod 200 "$WORK/subshell-fails"
  (fail 'recorded')
  finish
}
case_errors_journal_locked() {
  case_control
  chmod 200 "$WORK/subshell-errors"
  (run_error 'recorded')
}
case_late_journal_locked() {
  case_control
  chmod 200 "$WORK/subshell-fails"
  (fail 'recorded late')
}
kept_in() {
  local out
  out="$( (fresh_owned; run_cases "$2"; chmod 600 "$WORK/$1"; echo "kept=$(wc -l < "$WORK/$1" | tr -d ' ')") 2>&1)"
  verdict "TL6-7 a journal that cannot be read ($2) is a run error" "$out" 'cannot read the journal'
  verdict "TL6-7 ... and is not truncated ($2)" "$out" 'kept=1'
}

# TL6-8 and TL6-9: a run error that is pending is counted by the suite status, once; outside_case_failures answers 1
# for it and 0 when nothing was found.
pending_once() {
  : "$(run_error 'late')"
  suite_status 0
  suite_status 0
  echo "errors=$RUN_ERRORS"
}
outside_clean() {
  outside_case_failures
  echo "outside_status=$?"
}

# TL6-10 (QA N1): the journal is cleared when it is counted, so a run error of a subshell is not counted again after
# each case that follows.
case_subshell_error() {
  case_control
  (run_error 'only once')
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

tl6_tests() {
  t_life 'TL6-1 a peek after finish is a run error' 'after finish' case_late_peek
  verdict 'TL6-1 a send after finish is ONE run error, the helpers that it calls do not count again' \
    "$( (fresh_owned; run_cases case_late_send; run_report) 2>&1)" 'errors=1 lines=1'
  verdict 'TL6-1 control: a peek, a state_of and an item_count while the case is open are no error' \
    "$( (fresh_owned; run_cases case_peek_open; life_report) 2>&1)" 'errors=0 lines=1'
  verdict 'TL6-2 a failure before begin makes the case that follows FAIL' \
    "$( (fresh_owned; run_cases case_prepared_in_failure; life_report) 2>&1)" 'FAIL R1 P'
  verdict 'TL6-2 a failure of a subshell before begin makes the case that follows FAIL' \
    "$( (fresh_owned; run_cases case_prepared_in_subshell_failure; life_report) 2>&1)" 'FAIL R1 P'
  verdict 'TL6-2 control: a failure that outside_case_failures reported does not fail the case that follows' \
    "$( (fresh_owned; prepared_failure; run_cases case_control; life_report) 2>&1)" 'PASS R1 P'
  verdict 'TL6-2 control: the failures of a finished case are not carried into the next case' \
    "$( (fresh_owned; run_cases case_failing_case case_control2; life_report) 2>&1)" 'errors=0 lines=2'
  verdict 'TL6-2 control: ... the next case is a PASS' \
    "$( (fresh_owned; run_cases case_failing_case case_control2) 2>&1)" 'PASS R1 P'
  tl6_late_tests
}

tl6_late_tests() {
  t_life 'TL6-3 two late failures of a subshell are two run errors' 'errors=2 lines=1' case_two_late_failures
  t_life 'TL6-3 control: one late failure of a subshell is one run error' 'errors=1 lines=1' case_one_late_failure
  t_life 'TL6-5 a run error and a failure with a newline in their text are one count each' 'errors=2 lines=1' \
    case_error_with_newline
  t_life 'TL6-6 a case state that is not idle, open or closed is a run error' 'state of the case' case_state_garbage
  t_life 'TL6-6 a case state that is gone at the end of a case is a run error' 'state of the case' \
    case_state_gone_at_end
  kept_in subshell-fails case_fails_journal_locked
  kept_in subshell-errors case_errors_journal_locked
  kept_in subshell-fails case_late_journal_locked
  verdict 'TL6-8 a run error that is pending is counted by suite_status, once' \
    "$( (fresh_owned; run_cases case_control; pending_once) 2>&1)" 'errors=1'
  verdict 'TL6-9 control: outside_case_failures answers 0 when it found nothing' \
    "$( (fresh_owned; outside_clean) 2>&1)" 'outside_status=0'
  t_life 'TL6-10 a run error of a subshell is not counted again after the cases that follow' 'errors=1 lines=3' \
    case_subshell_error case_control case_control2
}

header_tests
lifecycle_tests
case_tests
tl6_tests
nul_tests
temp_tests
selftest_finish "round-4 self-test"
