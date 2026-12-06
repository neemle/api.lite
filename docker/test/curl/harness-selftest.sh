#!/usr/bin/env bash
# The self-test of the stage-3 curl harness (docker/test/curl/lib.sh, proc.sh and jsonwalk.awk), step 1 of stage
# curl-dev, before any demo exists. This file plants the weaknesses of a case, of run_cases and of the store check;
# plumbing-selftest.sh plants those of the process, the JSON walk, the tool classification and the files. The harness
# decides whether the stage may be green, so each way it could be fooled is planted, with a fake curl (selftest-lib.sh)
# and a fake /proc, and must be refused. B = the first review round, F = the second (see docs/testing.md):
#   B01 a case that asserts nothing          B02 a transport failure taken for a refusal (F28 also a redirect)
#   B03 another process owns the port        B04 an HTTP error taken for "ready" (F26 also a redirect)
#   B05 a missing case function              B06 a case function that logs no line   B07 one that logs two
#   B08 a store that cannot be read          B09 an empty or foreign JSON-RPC answer, D01 the wrong id
#   B10 a request whose status nobody checks B11 a snapshot that is no good answer   B12 a header with a bad suffix
#   F01 a function listed twice              F02 a preparation request that hides a failed case request
#   F03 a store read that fails in $(...)    F04 a readback that is no 200        F05 a body that is not byte-exact
#   F06 a header value with an extra item    F10 a JSON document that is not strict   F13 a nested decoy of the answer
#   F14 a security array that is not bearer  F15 JSON with other whitespace      F21 a refusal that changed the store
#   F22 a change of the fields only          F23 a store listing that is cut off  F25 a socket of another address
#   F28 a tool call that is no tool answer   F30 a run-error counter that does not count   F33 a stale file
# R3 = the third round (comment 1805914f of APIL-25): R3-01 a store that differs in bytes a string compare loses,
# R3-02 a refusal sent through send, R3-03 the count of items, R3-05 a journal of failures that cannot be written,
# R3-08 a contradictory JSON-RPC answer, R3-14 the bytes of a created answer, R3-15 an empty last duplicate header,
# R3-16 an expected body that was not written, R3-29 a case that must show FAIL, R3-30 a counter test that never ran.
# Every plant has a control that must pass, so a harness that refuses everything is caught as well. Each case plant says
# in its needle which failure it must produce and, where marked "one", that it produces only that one (F32). Exit status
# 1 when any plant was not refused or any control was refused.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/selftest-lib.sh
source "$here/selftest-lib.sh"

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
  begin R1 S UC-002.S1 b02
  FAKE_FAIL=1
  api GET /api/v1/items
  expect_not_success
  finish
}

case_redirect_is_no_refusal() {
  FAKE_S["DELETE /api/v1/items"]=302
  begin R1 N UC-001.AC1 f28
  api DELETE /api/v1/items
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

case_prep_hides_failure() {
  FAKE_S["DELETE /api/v1/items"]=500
  begin R1 N UC-001.AC1 f02
  api DELETE /api/v1/items
  send GET /api/v1/items
  expect_status 200
  finish
}

case_count_in_subshell() {
  begin R1 P UC-002.S1 f03
  api GET /api/v1/items
  expect_status 200
  FAKE_S["GET /api/v1/items"]=500
  local n
  n="$(item_count)"
  finish
}

case_readback_error() {
  begin R2 P UC-002.S1 f04
  api GET /api/v1/items/abc
  expect_status 200
  FAKE_S["GET /api/v1/items/abc"]=500
  readback /api/v1/items/abc
  expect_body '{"items":[]}'
  finish
}

case_readback_good() {
  begin R2 P UC-002.S1 control
  api GET /api/v1/items/abc
  expect_status 200
  readback /api/v1/items/abc
  expect_body '{"items":[]}'
  finish
}

case_trailing_newline() {
  FAKE_B["GET /api/v1/items"]=$'{"items":[]}\n'
  begin R1 P UC-002.S1 f05
  api GET /api/v1/items
  expect_status 200
  expect_body '{"items":[]}'
  finish
}

# rpc_case <fake answer> [ok|error]: ping with that answer, asserted as a tool result (or a tool error).
rpc_case() {
  FAKE_B["POST /mcp"]="$1"
  begin R9 P UC-008.S2 rpc
  rpc 1 ping '{}'
  if [ "${2:-ok}" = ok ]; then expect_tool_ok; else expect_tool_error; fi
  finish
}

case_empty_rpc_answer() { rpc_case ''; }
case_wrong_rpc_id() { rpc_case '{"jsonrpc":"2.0","id":9,"result":{}}'; }
case_good_rpc_answer() { rpc_case '{"jsonrpc":"2.0","id":1,"result":{}}'; }
case_rpc_trailing_text() { rpc_case '{"jsonrpc":"2.0","id":1,"result":{}} x'; }
case_rpc_truncated() { rpc_case '{"jsonrpc":"2.0","id":1,"result":{}'; }
case_rpc_nested_decoy() { rpc_case '{"x":{"jsonrpc":"2.0","id":1,"result":{}},"jsonrpc":"1.0","id":9}'; }
case_rpc_string_id() { rpc_case '{"jsonrpc":"2.0","id":"1","result":{}}'; }
case_rpc_nested_is_error() { rpc_case '{"jsonrpc":"2.0","id":1,"result":{"content":[{"isError":true}]}}' error; }
case_rpc_formatted() { rpc_case $'{\n  "jsonrpc" : "2.0",\n  "id" : 1,\n  "result" : { }\n}'; }

case_header_suffix() {
  FAKE_HEADERS='Allow: GETX'
  begin R1 N UC-001.AC1 b12
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow GET
  finish
}

case_header_extra_value() {
  FAKE_HEADERS='Allow: GET, POST, PATCH'
  begin R1 N UC-001.AC1 f06
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow 'GET, POST'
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
  FAKE_S["GET /api/v1/items"]=500
  begin R1 N UC-001.AC1 b08
  api DELETE /api/v1/items
  expect_status 200
  expect_store_unchanged '{"items":[]}'
  finish
}

case_store_changed() {
  begin R1 N UC-001.AC1 c05
  store_state
  local before="$STORE"
  FAKE_B["GET /api/v1/items"]='{"items":[{"id":"x"}]}'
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

# A refusal (405) after which the fake store differs; the case takes no snapshot itself (F21).
case_refusal_changes_items() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/items"]='{"items":[{"id":"x"}]}'
  begin R1 N UC-001.AC1 f21
  api DELETE /api/v1/items
  expect_status 405
  finish
}

case_refusal_changes_fields() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/fields"]='{"fields":[{"key":"k","kind":"text"}]}'
  begin R1 N UC-001.AC1 f22
  api DELETE /api/v1/items
  expect_status 405
  finish
}

case_refusal_keeps_store() {
  FAKE_S["DELETE /api/v1/items"]=405
  begin R1 N UC-001.AC1 control
  api DELETE /api/v1/items
  expect_status 405
  finish
}

case_tool_error_changes_store() {
  FAKE_B["POST /mcp"]='{"jsonrpc":"2.0","id":1,"result":{"isError":true}}'
  FAKE_MUTATE_ON="POST /mcp"
  FAKE_B["MUT GET /api/v1/items"]='{"items":[{"id":"x"}]}'
  begin R9 N UC-009.S2 f21
  rpc 1 tools/call '{"name":"items.create","arguments":{}}'
  expect_tool_error
  finish
}

case_truncated_listing() {
  FAKE_B["GET /api/v1/items"]='{"items":[{"id":"x"'
  begin R1 P UC-002.S1 f23
  api GET /api/v1/items
  expect_status 200
  finish
}

case_unreadable_fields() {
  FAKE_S["GET /api/v1/fields"]=500
  begin R1 P UC-002.S1 f23b
  api GET /api/v1/items
  expect_status 200
  finish
}

case_silent() { begin R1 P UC-002.S1 b06; }

case_twice() {
  case_control
  finish
}

# R3-01: after a refusal the store differs from the one before only by bytes a string compare loses.
case_store_newline() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/items"]=$'{"items":[]}\n'
  begin R1 N UC-001.AC1 r3-01
  api DELETE /api/v1/items
  expect_status 405
  finish
}

# QA3-F2: only the LAST listing of the snapshot (the fields) differs, by a trailing newline that a compare of
# $(cat a) with $(cat b) drops.
case_store_newline_last() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/fields"]=$'{"fields":[]}\n'
  begin R1 N UC-001.AC1 qa3-f2
  api DELETE /api/v1/items
  expect_status 405
  finish
}

# The same difference at the end of the snapshot, found by expect_store_unchanged.
case_store_newline_last_expect() {
  begin R1 N UC-001.AC1 qa3-f2b
  store_state
  local before="$STORE"
  FAKE_B["GET /api/v1/fields"]=$'{"fields":[]}\n'
  api DELETE /api/v1/items
  expect_status 200
  expect_store_unchanged "$before"
  finish
}

case_store_spaces() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/items"]='{"items": []}'
  begin R1 N UC-001.AC1 r3-01b
  api DELETE /api/v1/items
  expect_status 405
  finish
}

# R3-02: the refusal is a request sent through send, which is no request of the case.
case_send_refusal_changes_store() {
  FAKE_S["DELETE /api/v1/items"]=405
  FAKE_MUTATE_ON="DELETE /api/v1/items"
  FAKE_B["MUT GET /api/v1/items"]='{"items":[{"id":"x"}]}'
  begin R1 P UC-002.S1 r3-02
  api GET /api/v1/items
  expect_status 200
  send DELETE /api/v1/items
  finish
}

case_send_refusal_keeps_store() {
  FAKE_S["DELETE /api/v1/items"]=405
  begin R1 P UC-002.S1 control
  api GET /api/v1/items
  expect_status 200
  send DELETE /api/v1/items
  finish
}

# counted <listing>: what item_count says about that answer of GET /api/v1/items, and how many failures it recorded.
counted() {
  (
    fresh
    FAKE_B["GET /api/v1/items"]="$1"
    begin R1 P UC-002.S1 count
    echo "count=$(item_count)"
    collect_subshell_fails
    echo "fails=${#CASE_FAILS[@]}"
  ) 2>&1
}

# R3-05: the journal of the failures of a subshell cannot be written.
case_journal_unwritable() {
  begin R1 P UC-002.S1 r3-05
  rm -f "$WORK/subshell-fails"
  mkdir "$WORK/subshell-fails"
  echo ran
  (fail "a failure that must not be lost")
  echo survived
}

case_journal_blocked_at_begin() {
  rm -f "$WORK/subshell-fails"
  mkdir "$WORK/subshell-fails"
  begin R1 P UC-002.S1 r3-05b
}

case_journal_missing() {
  begin R1 P UC-002.S1 r3-05c
  api GET /api/v1/items
  expect_status 200
  rm -f "$WORK/subshell-fails"
  finish
}

# R3-08: contradictory JSON-RPC answers.
rpc_err_case() {
  FAKE_B["POST /mcp"]="$1"
  begin R9 N UC-008.S4 r3-08
  rpc 1 nothing '{}'
  "${2:-expect_rpc_error}" -32601
  finish
}

case_rpc_result_and_error() { rpc_err_case '{"jsonrpc":"2.0","id":1,"result":{},"error":{"code":-32601}}'; }
case_rpc_error_good() { rpc_err_case '{"jsonrpc":"2.0","id":1,"error":{"code":-32601}}'; }
case_rpc_code_twice() { rpc_err_case '{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"code":-32600}}'; }
case_rpc_error_not_object() { rpc_err_case '{"jsonrpc":"2.0","id":1,"error":-32601}'; }
case_tool_error_and_error() {
  rpc_err_case '{"jsonrpc":"2.0","id":1,"result":{"isError":true},"error":{"code":-1}}' expect_tool_error
}
case_tool_error_twice() {
  rpc_err_case '{"jsonrpc":"2.0","id":1,"result":{"isError":true,"isError":false}}' expect_tool_error
}

# R3-14: the answer to the creation ends in a newline, the readback does not.
created_case() {
  FAKE_B["POST /api/v1/items"]=$'{"id":"abc"}\n'
  FAKE_B["GET /api/v1/items/abc"]="$1"
  begin R3 P UC-002.S1 r3-14
  post_body /api/v1/items application/json '{}'
  expect_status 200
  local created="$BODY"
  readback /api/v1/items/abc
  expect_body "$created"
  finish
}

case_created_bytes_dropped() { created_case '{"id":"abc"}'; }
case_created_bytes_kept() { created_case $'{"id":"abc"}\n'; }

# R3-15: the last of two Allow headers is empty.
case_header_empty_duplicate() {
  FAKE_HEADERS=$'Allow: GET, POST\nAllow:'
  begin R1 N UC-001.AC1 r3-15
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow 'GET, POST'
  finish
}

case_header_empty_duplicate_crlf() {
  FAKE_HEADERS=$'Allow: GET, POST\r\nAllow:\r\n\r\n'
  begin R1 N UC-001.AC1 r3-15b
  api DELETE /api/v1/items
  expect_status 200
  expect_header allow 'GET, POST'
  finish
}

# R3-16: the file with the expected body cannot be written, and the one of the call before is still there.
case_expected_unwritable() {
  begin R1 P UC-002.S1 r3-16
  api GET /api/v1/items
  expect_status 200
  expect_body '{"items":[]}'
  chmod 400 "$WORK/expected"
  chmod 500 "$WORK"
  expect_body '{"items":[]}'
  chmod 700 "$WORK"
  finish
}

# run_report: the verdict lines of run_cases and the counter.
run_report() { echo "errors=$RUN_ERRORS lines=$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"; }

run_nothing() { run_cases no_such_case_function; run_report; }
run_silent() { run_cases case_silent; run_report; }
run_twice() { run_cases case_twice; run_report; }
run_listed_twice() { run_cases case_control case_control; run_report; }
run_good() { run_cases case_control; run_report; }
run_silent_broken_counter() {
  run_error() { echo "RUN-ERROR $*"; }
  run_silent
}

harness_tests() {
  t_case 'control: a checked case passes' 'PASS R1 P' present case_control
  t_case 'B01 a case that asserts nothing fails' 'made no assertion' present case_no_assertion
  t_case 'B02 a transport failure is no refusal' "refusal status of 4xx or 5xx" present case_transport_failure
  t_one 'F28 a redirect is no refusal' "refusal status of 4xx or 5xx" case_redirect_is_no_refusal
  t_case 'B10 an unchecked status fails the case' 'was checked by no assertion' present case_unchecked_status
  t_case 'B10 the first of two requests unchecked fails' 'was checked by no assertion' present case_second_unchecked
  t_one 'F02 a preparation request cannot hide a failed case request' 'was sent before the status of' \
    case_prep_hides_failure
  t_one 'F03 a store read that fails inside $(...) fails the case' '(in a subshell)' case_count_in_subshell
  t_one 'F04 a readback that is not 200 fails the case' 'readback of /api/v1/items/abc answered 500' case_readback_error
  t_case 'control: a 200 readback passes' 'PASS R2 P' present case_readback_good
  t_one 'F05 a body with a trailing newline is not the exact body' 'expected exactly' case_trailing_newline
  rpc_tests
  t_case 'B12 a header with a bad suffix is refused' 'FAIL R1 N' present case_header_suffix
  t_one 'F06 a header with an extra value is refused' "is 'GET, POST, PATCH', not exactly" case_header_extra_value
  t_case 'control: a good header passes' 'PASS R1 N' present case_header_good
  store_tests
}

rpc_tests() {
  t_case 'B09 an empty JSON-RPC answer is no tool result' 'FAIL R9 P' present case_empty_rpc_answer
  t_one 'D01 an answer with another id is refused' 'the top-level id is not 1' case_wrong_rpc_id
  t_case 'control: a good JSON-RPC answer passes' 'PASS R9 P' present case_good_rpc_answer
  t_case 'F15 a formatted JSON-RPC answer passes' 'PASS R9 P' present case_rpc_formatted
  t_case 'F10 text after the answer is refused' 'not one strict JSON object' present case_rpc_trailing_text
  t_case 'F10 a cut-off answer is refused' 'not one strict JSON object' present case_rpc_truncated
  t_case 'F13 a nested decoy does not make an answer' 'the top-level jsonrpc is not' present case_rpc_nested_decoy
  t_case 'F13 an id that is a string is not the id of the call' 'the top-level id is not 1' present case_rpc_string_id
  t_case 'F13 isError inside the content is no tool error' 'no result.isError true' present case_rpc_nested_is_error
}

store_tests() {
  t_case 'B08 an unreadable store fails the case' 'could not be read' present case_unreadable_store
  t_case 'C05 a store that changed fails the case' 'the store changed' present case_store_changed
  t_case 'control: an unchanged store passes' 'PASS R1 N' present case_store_same
  t_one 'F21 a refusal that changed the items fails, though the case takes no snapshot' \
    'the refused request changed the store' \
    case_refusal_changes_items
  t_one 'F22 a refusal that changed only the fields fails' 'the refused request changed the store' \
    case_refusal_changes_fields
  t_case 'control: a refusal that changed nothing passes' 'PASS R1 N' present case_refusal_keeps_store
  t_one 'F21 a tool error that changed the store fails' 'the refused request changed the store' \
    case_tool_error_changes_store
  t_one 'F23 a cut-off items listing is no readable store' 'could not be read as a JSON object' case_truncated_listing
  t_one 'F23 an unreadable fields listing is no readable store' '/api/v1/fields could not be read' \
    case_unreadable_fields
}

# t_run <name> <function> <message> <errors>: run_cases through that function: the message, and the counter.
t_run() {
  local out
  out="$( (fresh; "$2") 2>&1)"
  verdict "$1" "$out" "$3"
  verdict "$1 (it counts as a run error)" "$out" "$4"
}

run_tests() {
  t_run 'B05 a missing case function is a run error' run_nothing 'no_such_case_function is not a function' errors=1
  t_run 'B06 a case that logs no line is a run error' run_silent 'appended 0 line(s)' errors=1
  t_run 'B07 a case that logs two lines is a run error' run_twice 'appended 2 line(s)' errors=1
  t_run 'F01 a function listed twice is a run error and runs once' run_listed_twice 'is listed twice' 'errors=1 lines=1'
  t_run 'control: one logged case is no run error' run_good 'errors=0 lines=1' errors=0
  t_run 'F30 a counter that does not count shows as errors=0 (R3-30: and the function did run)' \
    run_silent_broken_counter 'appended 0 line(s)' 'errors=0 lines=0'
}

r3_store_tests() {
  t_one 'R3-01 a store that differs by a trailing newline is not the same store' \
    'the refused request changed the store' case_store_newline
  t_one 'QA3-F2 the last listing gaining a trailing newline is not the same store' \
    'the refused request changed the store' case_store_newline_last
  t_one 'QA3-F2 the same after expect_store_unchanged' 'the store changed' case_store_newline_last_expect
  t_one 'R3-01 a store that differs by whitespace is not the same store' 'the refused request changed the store' \
    case_store_spaces
  t_one 'R3-02 a refusal sent through send is checked too' 'the refused request changed the store' \
    case_send_refusal_changes_store
  t_case 'control: a refusal sent through send that changed nothing passes' 'PASS R1 P' present \
    case_send_refusal_keeps_store
  verdict 'R3-03 control: two items are 2' "$(counted '{"items":[{"id":"a"},{"id":"b"}]}')" 'count=2'
  verdict 'R3-03 no item is 0' "$(counted '{"items":[]}')" 'count=0'
  verdict 'R3-03 text that looks like an id is no item' \
    "$(counted '{"items":[{"id":"a","name":"\"id\":\"x\""}]}')" 'count=1'
  verdict 'R3-03 an items array of another object is not counted' \
    "$(counted '{"x":{"items":[1,2,3]},"items":[{"id":"a"}]}')" 'count=1'
  verdict 'R3-03 items that is no array is no count' "$(counted '{"items":{"a":1}}')" 'fails=1'
  verdict 'R3-03 items given twice is no count' "$(counted '{"items":[1],"items":[2]}')" 'fails=1'
  verdict 'R3-03 control: a readable listing records no failure' "$(counted '{"items":[1]}')" 'fails=0'
}

r3_journal_tests() {
  t_case 'R3-05 a failure that cannot be journaled in a subshell ends the run' 'survived' absent case_journal_unwritable
  t_case 'R3-05 the same case did run up to that point' 'ran' present case_journal_unwritable
  t_case 'R3-05 a journal that cannot be written at begin is a run error' 'RUN-ERROR cannot write the journal' present \
    case_journal_blocked_at_begin
  t_one 'R3-05 a journal that has gone missing fails the case' 'the journal of failures in a subshell is missing' \
    case_journal_missing
}

r3_rpc_tests() {
  t_one 'R3-08 a result beside an error is no error answer' 'holds both a result and an error' case_rpc_result_and_error
  t_case 'control: a plain JSON-RPC error answer passes' 'PASS R9 N' present case_rpc_error_good
  t_case 'R3-08 an error code given twice is refused' 'not one strict JSON object' present case_rpc_code_twice
  t_case 'R3-08 an error that is no object is refused' 'is not an object' present case_rpc_error_not_object
  t_one 'R3-08 a tool error beside a JSON-RPC error is refused' 'holds both a result and an error' \
    case_tool_error_and_error
  t_case 'R3-08 isError given twice is refused' 'not one strict JSON object' present case_tool_error_twice
}

r3_bytes_tests() {
  t_one 'R3-14 a creation answer with a trailing newline is not the readback without it' 'expected exactly' \
    case_created_bytes_dropped
  t_case 'control: a readback with the same bytes passes' 'PASS R3 P' present case_created_bytes_kept
  t_one 'R3-15 an empty last duplicate header is refused' "is '', not exactly" case_header_empty_duplicate
  t_one 'R3-15 an empty last duplicate header is refused (CRLF)' "is '', not exactly" case_header_empty_duplicate_crlf
  t_one 'R3-16 an expected body that could not be written fails the case' 'cannot write the expected body' \
    case_expected_unwritable
}

# R3-29: t_one itself must call a case that passed a failure.
r3_self_tests() {
  verdict 'R3-29 t_one reports a case that passed as a failure' \
    "$(t_one 'meta' 'PASS R1 P' case_control)" 'FAIL meta: the case printed FAIL and no PASS'
}

harness_tests
run_tests
r3_store_tests
r3_journal_tests
r3_rpc_tests
r3_bytes_tests
r3_self_tests
selftest_finish "harness self-test"
