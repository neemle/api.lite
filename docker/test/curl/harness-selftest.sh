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
  t_case 'F30 a counter that does not count shows as errors=0, so the tests above would catch it' 'errors=1' absent \
    run_silent_broken_counter
}

harness_tests
run_tests
selftest_finish "harness self-test"
