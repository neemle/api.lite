#!/usr/bin/env bash
# The harness of the stage-3 curl suite (docs/testing.md, "The curl suite"). Sourced by run-suite.sh, by the
# cases-*.sh files and by harness-selftest.sh; it runs nothing by itself.
#
# One case is begin ... finish:
#   begin <route> <P|N|S> <UC-###[.S#]> <text>   the route id of routes.txt, the class (positive, negative, security),
#                                                the use-case statement it verifies, what it shows; the title is
#                                                "[UC-004.S1] text", or "[SEC][UC-004.S1] text" for class S (701.4)
#   api <method> <path> [curl options]           one request over HTTP with curl; sets STATUS, BODY and HEADERS
#   expect_* ...                                 assertions on the last response; each failure is recorded
#   finish                                       the verdict: prints PASS or FAIL and appends one line to cases.tsv
# A case FAILS when: it made no assertion (a case that checks nothing proves nothing); a request of the case has its
# status checked by no assertion (expect_status, expect_not_success or an expect_tool_*/expect_rpc_error, which check
# it); no request of the case reached its own route (a positive case must use the route's verb, a negative or security
# case may use another verb on the route's path, which is how a verb refusal is shown); an assertion failed.
# Requests a case sends to get ready or to look (an item to read, the store before and after) go through send, which
# records nothing, so preparation never counts as coverage.
#
# run_cases runs the case functions and requires each to have appended exactly one line to cases.tsv and to have
# returned 0; run-suite.sh also writes the number of functions it was given, which coverage.sh compares with the lines.

SUITE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly SUITE_DIR
BASE="${SUITE_BASE:-http://127.0.0.1:5088}"
readonly JSON='content-type: application/json'
readonly TOKEN='authorization: Bearer demo-token'
# An id no item has: the demo makes its ids itself.
readonly NOT_AN_ITEM=00000000-0000-0000-0000-000000000001
RESULTS=""
WORK=""
STATUS=""
BODY=""
HEADERS=""
STORE=""
STATE=""
PEEK_STATUS=""
PEEK_BODY=""
RPC_ID=""
CASE_ROUTE=""
CASE_CLASS=""
CASE_TITLE=""
CASE_FAILS=()
REQS=()
ASSERTS=0
UNCHECKED=""
FAILED_CASES=0
RUN_ERRORS=0
EXPECTED_CASES=0

# init_suite <results folder>: empties the case log and the tool log, makes the scratch folder of the requests.
init_suite() {
  RESULTS="$1"
  WORK="$(mktemp -d)"
  : > "$RESULTS/cases.tsv"
  : > "$RESULTS/tools-hit.tsv"
  FAILED_CASES=0
  RUN_ERRORS=0
  EXPECTED_CASES=0
}

# route_reaches <route id> <method> <path> <exact: yes|no>: whether the request addresses that row of routes.txt;
# exact also needs the row's verb.
route_reaches() {
  local want="$1" method="$2" path="${3%%\?*}" exact="$4" id m tmpl re
  while read -r id m tmpl _; do
    [ "$id" = "$want" ] || continue
    re="${tmpl//./\\.}"
    re="^${re//\{*\}/[^/]+}\$"
    [[ "$path" =~ $re ]] || return 1
    [ "$exact" = no ] || [ "$m" = "$method" ]
    return
  done < "$SUITE_DIR/routes.txt"
  return 1
}

# send <method> <path> [curl options]: one request, no record (sets STATUS, BODY and HEADERS). STATUS is the number
# curl reports, or "curl failed: ..." when there was no HTTP answer.
send() {
  local method="$1" path="$2"
  shift 2
  rm -f "$WORK/body" "$WORK/headers"
  STATUS="$(curl -sS --max-time 20 --path-as-is -X "$method" -D "$WORK/headers" -o "$WORK/body" \
    -w '%{http_code}' "$@" "$BASE$path" 2> "$WORK/err")" || STATUS="curl failed: $(cat "$WORK/err")"
  BODY="$({ tr -d '\000' < "$WORK/body"; } 2> /dev/null || true)"
  HEADERS="$({ tr -d '\r' < "$WORK/headers"; } 2> /dev/null || true)"
}

# api <method> <path> [curl options]: a request of the case. The previous request of the case must have had its status
# checked before the next one is sent.
api() {
  unchecked_to_failure
  REQS+=("$1 $2")
  UNCHECKED="$1 $2"
  send "$@"
}

unchecked_to_failure() {
  [ -z "$UNCHECKED" ] || fail "the status of '$UNCHECKED' was checked by no assertion"
  UNCHECKED=""
}

# begin <route> <P|N|S> <UC-###[.S#][,UC-###[.S#]...]> <text>
begin() {
  CASE_ROUTE="$1"
  CASE_CLASS="$2"
  CASE_FAILS=()
  REQS=()
  ASSERTS=0
  UNCHECKED=""
  local tags="" uc
  for uc in $(tr ',' ' ' <<< "$3"); do tags+="[$uc]"; done
  [ "$2" != S ] || tags="[SEC]$tags"
  CASE_TITLE="$tags $4"
}

fail() { CASE_FAILS+=("$*"); }

# asserted: every expect_* counts itself, so that a case that asserts nothing can be told from one that passed.
asserted() { ASSERTS=$((ASSERTS + 1)); }

# finish: the case's verdict (see the head of this file).
finish() {
  local req exact=no result=PASS reached=no
  unchecked_to_failure
  [ "$ASSERTS" -gt 0 ] || fail "the case made no assertion"
  [ "$CASE_CLASS" != P ] || exact=yes
  for req in "${REQS[@]}"; do
    if route_reaches "$CASE_ROUTE" "${req%% *}" "${req#* }" "$exact"; then reached=yes; fi
  done
  [ "$reached" = yes ] || fail "no request of the case reached $CASE_ROUTE"
  if [ "${#CASE_FAILS[@]}" -gt 0 ]; then
    result=FAIL
    FAILED_CASES=$((FAILED_CASES + 1))
  fi
  printf '%s\t%s\t%s\t%s\n' "$CASE_ROUTE" "$CASE_CLASS" "$result" "$CASE_TITLE" >> "$RESULTS/cases.tsv" ||
    run_error "cannot write $RESULTS/cases.tsv"
  echo "$result $CASE_ROUTE $CASE_CLASS $CASE_TITLE"
  for req in "${CASE_FAILS[@]}"; do echo "    - $req"; done
}

run_error() {
  echo "RUN-ERROR $*"
  RUN_ERRORS=$((RUN_ERRORS + 1))
}

# run_cases <case function...>: each must exist, return 0 and append exactly one line to cases.tsv.
run_cases() {
  local fn before after
  EXPECTED_CASES=$((EXPECTED_CASES + $#))
  for fn in "$@"; do
    if ! declare -F "$fn" > /dev/null; then
      run_error "$fn is not a function"
      continue
    fi
    before="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    "$fn" || run_error "$fn returned status $?"
    after="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    [ $((after - before)) -eq 1 ] || run_error "$fn appended $((after - before)) line(s) to cases.tsv, expected 1"
  done
}

expect_status() {
  asserted
  UNCHECKED=""
  [ "$STATUS" = "$1" ] || fail "status $STATUS, expected $1; body: ${BODY:0:300}"
}

expect_body() {
  asserted
  [ "$BODY" = "$1" ] || fail "body ${BODY:0:300}; expected $1"
}

expect_has() {
  asserted
  [[ "$BODY" == *"$1"* ]] || fail "body lacks '$1'; body: ${BODY:0:300}"
}

expect_lacks() {
  asserted
  [[ "$BODY" != *"$1"* ]] || fail "body holds '$1'; body: ${BODY:0:300}"
}

# expect_match <extended regex>: the whole body matches.
expect_match() {
  asserted
  local re="^($1)\$"
  [[ "$BODY" =~ $re ]] || fail "body ${BODY:0:300} does not match $1"
}

# expect_header <name> <extended regex for the value>: the value is the regex, then the end or ; , or a blank.
expect_header() {
  asserted
  grep -qiE "^$1:[[:space:]]*($2)([;, ]|\$)" <<< "$HEADERS" ||
    fail "header $1 is not like '$2'; headers: ${HEADERS//$'\n'/ | }"
}

# expect_not_success: the request was refused with an HTTP status of 3xx, 4xx or 5xx, whichever the application chose.
# A transport failure (no HTTP answer) is no refusal.
expect_not_success() {
  asserted
  UNCHECKED=""
  [[ "$STATUS" =~ ^[345][0-9][0-9]$ ]] || fail "status '$STATUS', expected a refusal status of 3xx, 4xx or 5xx"
}

# expect_no_trace: a refusal carries no stack trace.
expect_no_trace() {
  asserted
  [[ "$BODY" != *Exception* && "$BODY" != *"   at "* ]] || fail "the answer carries a stack trace: ${BODY:0:300}"
}

# id_of <json>: the first "id" string of an item.
id_of() { sed -n 's/.*"id":"\([^"]*\)".*/\1/p' <<< "$1"; }

# seed_item <name> <quantity>: makes an item (not a request of the case) and sets SEED_ID.
seed_item() {
  send POST /api/v1/items -H "$JSON" -d "{\"name\":\"$1\",\"quantity\":$2}"
  SEED_ID="$(id_of "$BODY")"
  [ -n "$SEED_ID" ] && [ "$STATUS" = 200 ] || fail "could not prepare an item: status $STATUS, $BODY"
}

# peek <path>: a GET that is not a request of the case and leaves STATUS, BODY and HEADERS as the case's last request
# left them; the answer is in PEEK_STATUS and PEEK_BODY.
peek() {
  local status="$STATUS" body="$BODY" headers="$HEADERS"
  send GET "$1"
  PEEK_STATUS="$STATUS"
  PEEK_BODY="$BODY"
  STATUS="$status"
  BODY="$body"
  HEADERS="$headers"
}

# store_state: reads the whole store into STORE. A store that cannot be read fails the case, so that an unreadable store
# is never taken for an empty one.
store_state() {
  peek /api/v1/items
  STORE="$PEEK_BODY"
  if [ "$PEEK_STATUS" != 200 ] || [[ "$STORE" != '{"items":['* ]]; then
    fail "the store could not be read: status $PEEK_STATUS, $STORE"
    STORE="unreadable"
  fi
}

# expect_store_unchanged <state from store_state>: the store is the same as before, byte for byte, and still readable.
expect_store_unchanged() {
  asserted
  store_state
  [ "$STORE" = "$1" ] || fail "the store changed: before ${1:0:200}, after ${STORE:0:200}"
}

# item_count: how many items the store holds now.
item_count() {
  store_state
  grep -o '"id":"' <<< "$STORE" | wc -l | tr -d ' '
}

# rpc <id> <method> <params json>: a JSON-RPC call on /mcp as the demo's caller; RPC_ID is what the answer must echo.
rpc() {
  RPC_ID="$1"
  api POST /mcp -H "$JSON" -H "$TOKEN" -d "{\"jsonrpc\":\"2.0\",\"id\":$1,\"method\":\"$2\",\"params\":$3}"
}

# tool_call <id> <tool> <arguments json>: tools/call; the tool, whether it answered an error and the class of the case
# go to tools-hit.tsv (coverage.sh wants an accepted, a refused and a security call per tool).
tool_call() {
  rpc "$1" tools/call "{\"name\":\"$2\",\"arguments\":$3}"
  local kind=ok
  [[ "$BODY" == *'"isError":true'* || "$BODY" == *'"error":{'* ]] && kind=error
  printf '%s\t%s\t%s\n' "$2" "$kind" "$CASE_CLASS" >> "$RESULTS/tools-hit.tsv"
}

# expect_rpc_answer: an HTTP 200 JSON-RPC answer to the call that was just sent, with that call's id.
expect_rpc_answer() {
  expect_status 200
  expect_has '"jsonrpc":"2.0"'
  expect_has "\"id\":$RPC_ID,"
}

# The three shapes of an answer on /mcp: a tool result, a tool error (an HTTP 200 saying isError), a JSON-RPC error.
expect_tool_ok() {
  expect_rpc_answer
  expect_has '"result":{'
  expect_lacks '"isError":true'
  expect_lacks '"error":{'
}

expect_tool_error() {
  expect_rpc_answer
  expect_has '"isError":true'
}

# expect_rpc_error <code>
expect_rpc_error() {
  expect_rpc_answer
  expect_has "\"error\":{\"code\":$1,"
}

# nest <depth> <open> <leaf> <close>: <open> repeated depth times, the leaf, then <close> repeated depth times.
nest() {
  local i
  for ((i = 0; i < $1; i++)); do printf '%s' "$2"; done
  printf '%s' "$3"
  for ((i = 0; i < $1; i++)); do printf '%s' "$4"; done
}

# post_body <path> <content type> <body>: a POST with that content type and body.
post_body() { api POST "$1" -H "content-type: $2" -d "$3"; }

# put_body <path> <content type> <body>
put_body() { api PUT "$1" -H "content-type: $2" -d "$3"; }

# walk_json <operations|secured|tools> <json>: what jsonwalk.awk finds in the document.
walk_json() { printf '%s' "$2" | awk -v mode="$1" -f "$SUITE_DIR/jsonwalk.awk"; }

# require_snapshot <prefix>: the response just read is an HTTP 200 whose body starts as given and ends as an object.
require_snapshot() {
  if [ "$STATUS" = 200 ] && [[ "$BODY" == "$1"* && "$BODY" == *"}" ]]; then return 0; fi
  echo "FAIL the snapshot is not a good answer: status $STATUS, ${BODY:0:200}"
  return 1
}

# state_of <path>: reads a GET resource (not a request of the case) into STATE; a resource that cannot be read fails the
# case. expect_state_unchanged <path> <state from state_of>: it is the same as before, byte for byte.
state_of() {
  peek "$1"
  STATE="$PEEK_BODY"
  [ "$PEEK_STATUS" = 200 ] || { fail "could not read $1: status $PEEK_STATUS, ${PEEK_BODY:0:200}"; STATE=unreadable; }
}

expect_state_unchanged() {
  asserted
  state_of "$1"
  [ "$STATE" = "$2" ] || fail "$1 changed: before ${2:0:200}, after ${STATE:0:200}"
}
