#!/usr/bin/env bash
# APIL-25 FULL round 6 (reviewer artifacts R6-1 to R6-8 and R6-X1, attachment 4abb7410 of APIL-25, placed by the TL,
# section 803). Protected regression guards of section 803.8: never weakened or deleted; the harness is fixed, not this
# file. Edits to the reviewer's text, all of them: this header, the two lines that find and source the harness (the
# folder above guards/; HARNESS_DIR still overrides it), because the reviewer's file sat next to selftest-lib.sh, and
# the helpers life_report, t_life and case_control, which are copied from round4-selftest.sh. The blocks that
# chmod the journals need a user who is not root (the stage's).
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
source "$H/selftest-lib.sh" || exit 2
own_tmp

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
case_control() {
  begin R1 P UC-002.S1 control
  api GET /api/v1/items
  expect_status 200
  finish
}

case_peek_after_finish() {
case_control
peek /api/v1/items
}
t_life 'R6-1 peek after finish is a run error' \
'after finish' case_peek_after_finish

case_failed_preparation() {
fail "preparation failed"
case_control
}
case_failed_subshell_preparation() {
(fail "preparation failed in a subshell")
case_control
}
verdict 'R6-2a preparation failure survives begin' \
"$( (fresh_owned
run_cases case_failed_preparation
life_report) 2>&1)" \
'suite=red'
verdict 'R6-2b subshell preparation failure survives begin' \
"$( (fresh_owned
run_cases case_failed_subshell_preparation
life_report) 2>&1)" \
'suite=red'

case_two_late_subshell_failures() {
case_control
(fail "first late failure"
fail "second late failure")
}
t_life 'R6-3 each late subshell failure is counted' \
'errors=2 lines=1' case_two_late_subshell_failures

case_late_subshell_failure() {
case_control
(fail "late failure")
}
case_empty_function() {
:
}
t_life 'R6-4 a late failure is counted only once' \
'errors=2 lines=1' \
case_late_subshell_failure case_empty_function

case_multiline_subshell_error() {
case_control
(run_error $'first line\nsecond line')
}
t_life 'R6-5 a multiline run error counts once' \
'errors=1 lines=1' case_multiline_subshell_error

case_missing_lifecycle_state() {
case_control
rm -f "$WORK/case-state"
expect_status 200
}
verdict 'R6-6 missing lifecycle state fails the run' \
"$( (fresh_owned
run_cases case_missing_lifecycle_state
life_report) 2>&1)" \
'suite=red'

case_unreadable_failure_journal() {
begin R1 P UC-002.S1 unreadable journal
api GET /api/v1/items
expect_status 200

chmod 200 "$WORK/subshell-fails"
(fail "recorded failure")

finish
chmod 600 "$WORK/subshell-fails"
}
case_unreadable_error_journal() {
case_control

chmod 200 "$WORK/subshell-errors"
(run_error "recorded run error")
}
verdict 'R6-7a unreadable failure journal fails the run' \
"$( (fresh_owned
run_cases case_unreadable_failure_journal
life_report) 2>&1)" \
'suite=red'
verdict 'R6-7b unreadable error journal fails the run' \
"$( (fresh_owned
run_cases case_unreadable_error_journal
chmod 600 "$WORK/subshell-errors"
life_report) 2>&1)" \
'suite=red'

verdict 'R6-8 pending run errors prevent a green suite' \
"$( (fresh_owned
run_cases case_control
: "$(run_error 'late run error')"
life_report) 2>&1)" \
'suite=red'

verdict 'outside_case_failures reports collected errors' \
"$( (fresh_owned
(run_error "outside a case")
outside_case_failures
echo "outside_status=$?") 2>&1)" \
'outside_status=1'

selftest_finish "round-6 reviewer artifacts"
