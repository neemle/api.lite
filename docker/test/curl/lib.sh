#!/usr/bin/env bash
# The harness of the stage-3 curl suite (docs/testing.md, "The curl suite"). Sourced by run-suite.sh and by the
# cases-*.sh files; it runs nothing by itself.
#
# One case is begin ... finish:
#   begin <route> <P|N|S> <UC-###[.S#]> <text>   the route id of routes.txt, the class (positive, negative, security),
#                                                the use-case statement it verifies, what it shows; the title is
#                                                "[UC-004.S1] text", or "[SEC][UC-004.S1] text" for class S (701.4)
#   api <method> <path> [curl options]           one request over HTTP with curl; sets STATUS, BODY and HEADERS
#   expect_* ...                                 assertions on the last response; each failure is recorded
#   finish                                       checks the case really sent a request to its route, prints
#                                                PASS or FAIL and appends one line to <results>/cases.tsv
# What coverage.sh later reads is that file, not the case functions: a route counts as covered only by cases that
# passed and whose own requests reached it (a positive case must use the route's verb; a negative or security case
# may use another verb on the route's path, which is how a verb refusal is shown).
#
# Requests a case sends to get ready (an item to read, a field to define) go through send, which records nothing, so
# preparation never counts as coverage.

SUITE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly SUITE_DIR
BASE="${SUITE_BASE:-http://127.0.0.1:5088}"
readonly JSON='content-type: application/json'
readonly TOKEN='authorization: Bearer demo-token'
RESULTS=""
WORK=""
STATUS=""
BODY=""
HEADERS=""
CASE_ROUTE=""
CASE_CLASS=""
CASE_TITLE=""
CASE_FAILS=()
REQS=()
FAILED_CASES=0

# init_suite <results folder>: empties the case log and the tool log, makes the scratch folder of the requests.
init_suite() {
  RESULTS="$1"
  WORK="$(mktemp -d)"
  : > "$RESULTS/cases.tsv"
  : > "$RESULTS/tools-hit.tsv"
  FAILED_CASES=0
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

# send <method> <path> [curl options]: one request, no record (sets STATUS, BODY and HEADERS).
send() {
  local method="$1" path="$2"
  shift 2
  rm -f "$WORK/body" "$WORK/headers"
  STATUS="$(curl -sS --max-time 20 --path-as-is -X "$method" -D "$WORK/headers" -o "$WORK/body" \
    -w '%{http_code}' "$@" "$BASE$path" 2> "$WORK/err")" || STATUS="curl failed: $(cat "$WORK/err")"
  BODY="$(tr -d '\000' < "$WORK/body" 2> /dev/null || true)"
  HEADERS="$(tr -d '\r' < "$WORK/headers" 2> /dev/null || true)"
}

# api <method> <path> [curl options]: a request of the case; the case's route must be among the ones it sends.
api() {
  REQS+=("$1 $2")
  send "$@"
}

# begin <route> <P|N|S> <UC-###[.S#][,UC-###[.S#]...]> <text>
begin() {
  CASE_ROUTE="$1"
  CASE_CLASS="$2"
  CASE_FAILS=()
  REQS=()
  local tags="" uc
  for uc in $(tr ',' ' ' <<< "$3"); do tags+="[$uc]"; done
  [ "$2" != S ] || tags="[SEC]$tags"
  CASE_TITLE="$tags $4"
}

fail() { CASE_FAILS+=("$*"); }

# finish: the case's verdict. A case that sent no request to its own route fails: it proved nothing about it.
finish() {
  local req exact=no result=PASS reached=no
  [ "$CASE_CLASS" != P ] || exact=yes
  for req in "${REQS[@]}"; do
    if route_reaches "$CASE_ROUTE" "${req%% *}" "${req#* }" "$exact"; then reached=yes; fi
  done
  [ "$reached" = yes ] || fail "no request of the case reached $CASE_ROUTE"
  if [ "${#CASE_FAILS[@]}" -gt 0 ]; then
    result=FAIL
    FAILED_CASES=$((FAILED_CASES + 1))
  fi
  printf '%s\t%s\t%s\t%s\n' "$CASE_ROUTE" "$CASE_CLASS" "$result" "$CASE_TITLE" >> "$RESULTS/cases.tsv"
  echo "$result $CASE_ROUTE $CASE_CLASS $CASE_TITLE"
  for req in "${CASE_FAILS[@]}"; do echo "    - $req"; done
}

expect_status() { [ "$STATUS" = "$1" ] || fail "status $STATUS, expected $1; body: ${BODY:0:300}"; }

expect_body() { [ "$BODY" = "$1" ] || fail "body ${BODY:0:300}; expected $1"; }

expect_has() { [[ "$BODY" == *"$1"* ]] || fail "body lacks '$1'; body: ${BODY:0:300}"; }

expect_lacks() { [[ "$BODY" != *"$1"* ]] || fail "body holds '$1'; body: ${BODY:0:300}"; }

# expect_match <extended regex>: the whole body matches.
expect_match() {
  local re="^($1)\$"
  [[ "$BODY" =~ $re ]] || fail "body ${BODY:0:300} does not match $1"
}

# expect_header <name> <extended regex for the value>
expect_header() {
  grep -qiE "^$1:[[:space:]]*$2" <<< "$HEADERS" || fail "header $1 is not like '$2'; headers: ${HEADERS//$'\n'/ | }"
}

# expect_not_success: the request was refused, whatever status the application then decides to answer.
expect_not_success() {
  case "$STATUS" in
    2*) fail "status $STATUS, expected a refusal; body: ${BODY:0:300}" ;;
  esac
}

# expect_no_trace: a refusal carries no stack trace.
expect_no_trace() {
  [[ "$BODY" != *Exception* && "$BODY" != *"   at "* ]] || fail "the answer carries a stack trace: ${BODY:0:300}"
}

# id_of <json>: the first "id" string of an item.
id_of() { sed -n 's/.*"id":"\([^"]*\)".*/\1/p' <<< "$1"; }

# seed_item <name> <quantity>: makes an item (not a request of the case) and sets SEED_ID.
seed_item() {
  send POST /api/v1/items -H "$JSON" -d "{\"name\":\"$1\",\"quantity\":$2}"
  SEED_ID="$(id_of "$BODY")"
  [ -n "$SEED_ID" ] || fail "could not prepare an item: status $STATUS, $BODY"
}

# item_count: how many items the demo holds now (not a request of the case).
item_count() {
  send GET /api/v1/items
  grep -o '"id":"' <<< "$BODY" | wc -l | tr -d ' '
}

# rpc <id> <method> <params json>: a JSON-RPC call on /mcp as the demo's caller.
rpc() {
  api POST /mcp -H "$JSON" -H "$TOKEN" -d "{\"jsonrpc\":\"2.0\",\"id\":$1,\"method\":\"$2\",\"params\":$3}"
}

# tool_call <id> <tool> <arguments json>: tools/call; the tool and whether it answered an error go to tools-hit.tsv.
tool_call() {
  rpc "$1" tools/call "{\"name\":\"$2\",\"arguments\":$3}"
  local kind=ok
  [[ "$BODY" == *'"isError":true'* || "$BODY" == *'"error":{'* ]] && kind=error
  printf '%s\t%s\n' "$2" "$kind" >> "$RESULTS/tools-hit.tsv"
}

# The three shapes of an answer on /mcp: a tool result, a tool error (an HTTP 200 saying isError), a JSON-RPC error.
expect_tool_ok() {
  expect_status 200
  expect_lacks '"isError":true'
  expect_lacks '"error":{'
}

expect_tool_error() {
  expect_status 200
  expect_has '"isError":true'
}

# expect_rpc_error <code>
expect_rpc_error() {
  expect_status 200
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

# An id no item has: the demo makes its ids itself.
readonly NOT_AN_ITEM=00000000-0000-0000-0000-000000000001
