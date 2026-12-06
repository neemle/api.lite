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
# it); a preparation or readback request (send) was made while the status of a request of the case was still unchecked;
# no request of the case reached its own route (a positive case must use the route's verb, a negative or security case
# may use another verb on the route's path, which is how a verb refusal is shown); a refused request (status 4xx or 5xx,
# an isError tool result, a JSON-RPC error) changed the whole store, which api reads (items and fields) before every
# request and expect_* reads again after a refusal; a store that cannot be read as strict JSON; an assertion failed;
# a failure was recorded inside a subshell (a $(...) that calls a function which fails).
# Requests a case sends to get ready or to look (an item to read, the store before and after) go through send, which
# records nothing, so preparation never counts as coverage.
#
# run_cases runs the case functions, each once, and requires each to have appended exactly one line to cases.tsv (its
# fifth column names the function) and to have returned 0. It records the registered names in cases-expected.txt, which
# coverage.sh compares with the function names of cases.tsv.

SUITE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly SUITE_DIR
BASE="${SUITE_BASE:-http://127.0.0.1:5088}"
readonly JSON='content-type: application/json'
# What the controllers of the demo answer, and what the library's own routes (/openapi.json, /mcp) and the demo's
# MapGet answer.
readonly JSON_TYPE='application/json; charset=utf-8'
readonly JSON_PLAIN='application/json'
readonly TOKEN='authorization: Bearer demo-token'
# An id no item has: the demo makes its ids itself.
readonly NOT_AN_ITEM=00000000-0000-0000-0000-000000000001
RESULTS=""
WORK=""
MAIN_PID=""
STATUS=""
BODY=""
BODY_FILE=""
HEADERS=""
SEQ=0
STORE=""
STATE=""
SNAP_BEFORE=""
SNAP_NOW=""
LISTING=""
PEEK_STATUS=""
PEEK_BODY=""
RPC_ID=""
RPC_TOP=""
CASE_FN=""
CASE_ROUTE=""
CASE_CLASS=""
CASE_TITLE=""
CASE_FAILS=()
REQS=()
ASSERTS=0
UNCHECKED=""
FAILED_CASES=0
RUN_ERRORS=0
RAN_CASES=" "

# init_suite <results folder>: removes everything an earlier run left there, empties the case log and the tool log,
# makes the scratch folder of the requests. Fails when the logs cannot be written.
init_suite() {
  RESULTS="$1"
  WORK="$(mktemp -d)"
  MAIN_PID="$BASHPID"
  rm -f "$RESULTS/openapi.json" "$RESULTS/tools-list.json" "$RESULTS/cases-expected.txt" "$RESULTS/coverage.log"
  if ! { : > "$RESULTS/cases.tsv" && : > "$RESULTS/tools-hit.tsv"; }; then
    echo "init_suite: cannot write in $RESULTS" >&2
    return 1
  fi
  FAILED_CASES=0
  RUN_ERRORS=0
  RAN_CASES=" "
  CASE_FN=""
}

# write_file <path> <content>: the file is replaced by a fresh one. The old file is removed first, so a write that fails
# never leaves old content to be read as new; a failed write is a run error.
write_file() {
  rm -f "$1" "$1.new"
  if printf '%s' "$2" > "$1.new" && mv "$1.new" "$1"; then return 0; fi
  run_error "cannot write $1"
  return 1
}

# suite_status <coverage status>: 0 only when the coverage check passed, every case passed and nothing went wrong.
suite_status() { [ "$1" -eq 0 ] && [ "$FAILED_CASES" -eq 0 ] && [ "$RUN_ERRORS" -eq 0 ]; }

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

# transport <method> <path> [curl options]: one request, no record (sets STATUS, BODY, BODY_FILE and HEADERS). STATUS is
# the number curl reports, or "curl failed: ..." when there was no HTTP answer. BODY_FILE holds the answer byte for
# byte.
transport() {
  local method="$1" path="$2"
  shift 2
  SEQ=$((SEQ + 1))
  BODY_FILE="$WORK/body.$SEQ"
  rm -f "$WORK/headers"
  STATUS="$(curl -sS --max-time 20 --path-as-is -X "$method" -D "$WORK/headers" -o "$BODY_FILE" \
    -w '%{http_code}' "$@" "$BASE$path" 2> "$WORK/err")" || STATUS="curl failed: $(cat "$WORK/err")"
  BODY="$({ tr -d '\000' < "$BODY_FILE"; } 2> /dev/null || true)"
  HEADERS="$({ tr -d '\r' < "$WORK/headers"; } 2> /dev/null || true)"
}

# send <method> <path> [curl options]: a preparation or readback request, no record. It is refused while the status of
# a request of the case is unchecked, because it would overwrite the answer that still has to be checked.
send() {
  if [ -n "$UNCHECKED" ]; then
    fail "a request was sent before the status of '$UNCHECKED' was checked"
    UNCHECKED=""
  fi
  transport "$@"
}

# api <method> <path> [curl options]: a request of the case. The previous request of the case must have had its status
# checked before the next one is sent. The whole store is read first (SNAP_BEFORE) for the check after a refusal.
api() {
  unchecked_to_failure
  read_store
  SNAP_BEFORE="$SNAP_NOW"
  REQS+=("$1 $2")
  UNCHECKED="$1 $2"
  transport "$@"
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
  SNAP_BEFORE=""
  rm -f "$WORK/subshell-fails"
  local tags="" uc
  for uc in $(tr ',' ' ' <<< "$3"); do tags+="[$uc]"; done
  [ "$2" != S ] || tags="[SEC]$tags"
  CASE_TITLE="$tags $4"
}

# fail <text>: records a failure of the case. In a subshell (a $(...) that calls a function) the failure goes to a file
# that finish reads, so it is never lost with the subshell.
fail() {
  if [ -n "$WORK" ] && [ "$BASHPID" != "$MAIN_PID" ]; then
    printf '%s\n' "$*" >> "$WORK/subshell-fails"
    return 0
  fi
  CASE_FAILS+=("$*")
}

collect_subshell_fails() {
  local line
  [ -f "$WORK/subshell-fails" ] || return 0
  while IFS= read -r line; do CASE_FAILS+=("(in a subshell) $line"); done < "$WORK/subshell-fails"
  rm -f "$WORK/subshell-fails"
}

# asserted: every expect_* counts itself, so that a case that asserts nothing can be told from one that passed.
asserted() { ASSERTS=$((ASSERTS + 1)); }

# finish: the case's verdict (see the head of this file).
finish() {
  local req exact=no result=PASS reached=no
  unchecked_to_failure
  collect_subshell_fails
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
  printf '%s\t%s\t%s\t%s\t%s\n' "$CASE_ROUTE" "$CASE_CLASS" "$result" "$CASE_TITLE" "${CASE_FN:--}" \
    >> "$RESULTS/cases.tsv" || run_error "cannot write $RESULTS/cases.tsv"
  echo "$result $CASE_ROUTE $CASE_CLASS $CASE_TITLE"
  for req in "${CASE_FAILS[@]}"; do echo "    - $req"; done
}

run_error() {
  echo "RUN-ERROR $*"
  RUN_ERRORS=$((RUN_ERRORS + 1))
}

# run_cases <case function...>: each name is registered in cases-expected.txt and run once; each function must exist,
# return 0 and append exactly one line to cases.tsv. A name given twice is a run error, and runs once.
run_cases() {
  local fn before after
  printf '%s\n' "$@" >> "$RESULTS/cases-expected.txt" || run_error "cannot write cases-expected.txt"
  for fn in "$@"; do
    if [[ "$RAN_CASES" == *" $fn "* ]]; then
      run_error "$fn is listed twice, it would run twice"
      continue
    fi
    RAN_CASES+="$fn "
    if ! declare -F "$fn" > /dev/null; then
      run_error "$fn is not a function"
      continue
    fi
    CASE_FN="$fn"
    before="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    "$fn" || run_error "$fn returned status $?"
    after="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    [ $((after - before)) -eq 1 ] || run_error "$fn appended $((after - before)) line(s) to cases.tsv, expected 1"
  done
  CASE_FN=""
}

# is_refusal <status>: a refusal is an HTTP status of 4xx or 5xx.
is_refusal() { [[ "$1" =~ ^[45][0-9][0-9]$ ]]; }

# refusal_check: the request just refused must not have changed the store (the whole store: items and fields).
refusal_check() {
  UNCHECKED=""
  read_store
  [ "$SNAP_NOW" = "$SNAP_BEFORE" ] ||
    fail "the refused request changed the store: before ${SNAP_BEFORE:0:200}, after ${SNAP_NOW:0:200}"
}

expect_status() {
  asserted
  UNCHECKED=""
  [ "$STATUS" = "$1" ] || fail "status $STATUS, expected $1; body: ${BODY:0:300}"
  if is_refusal "$1"; then refusal_check; fi
}

# expect_body <text>: the answer is exactly that text, byte for byte (no trailing newline, no NUL).
expect_body() {
  asserted
  printf '%s' "$1" > "$WORK/expected"
  cmp -s "$BODY_FILE" "$WORK/expected" || fail "body ${BODY:0:300}; expected exactly $1"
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

# expect_header <name> <extended regex>: the header is there and each of its values is exactly the regex (so a value
# with a suffix, such as "GET, POST, PATCH" for "GET, POST", is refused); a case that allows parameters writes them in.
expect_header() {
  asserted
  local values value
  values="$(awk -F: -v n="$1" 'tolower($1) == tolower(n) { sub(/^[^:]*:[ \t]*/, ""); sub(/[ \t]+$/, ""); print }' \
    <<< "$HEADERS")"
  [ -n "$values" ] || { fail "header $1 is absent; headers: ${HEADERS//$'\n'/ | }"; return; }
  while IFS= read -r value; do
    [[ "$value" =~ ^($2)$ ]] || fail "header $1 is '$value', not exactly '$2'"
  done <<< "$values"
}

# expect_not_success: the request was refused with an HTTP status of 4xx or 5xx, whichever the application chose, and
# the store is unchanged. A redirect and a transport failure (no HTTP answer) are no refusal.
expect_not_success() {
  asserted
  UNCHECKED=""
  is_refusal "$STATUS" || fail "status '$STATUS', expected a refusal status of 4xx or 5xx"
  refusal_check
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

# readback <path>: a GET that is not a request of the case, which must answer 200; BODY is then what it read.
readback() {
  asserted
  send GET "$1"
  [ "$STATUS" = 200 ] || fail "the readback of $1 answered $STATUS, not 200: ${BODY:0:200}"
}

# peek <path>: a GET that is not a request of the case and leaves STATUS, BODY and HEADERS as the case's last request
# left them; the answer is in PEEK_STATUS and PEEK_BODY.
peek() {
  local status="$STATUS" body="$BODY" headers="$HEADERS" file="$BODY_FILE"
  send GET "$1"
  PEEK_STATUS="$STATUS"
  PEEK_BODY="$BODY"
  STATUS="$status"
  BODY="$body"
  HEADERS="$headers"
  BODY_FILE="$file"
}

# member_of <walk output> <member>: the value the strict JSON walk (walk_json top) printed for that member, or nothing.
member_of() { awk -F'\t' -v m="$2" '$1 == m { print $2; exit }' <<< "$1"; }

# read_listing <path> <member>: reads a listing of the store; it must be a 200 answer that is one strict JSON object
# whose <member> is an array. Sets LISTING; anything else fails the case, so an unreadable store is never an empty one.
read_listing() {
  local top
  peek "$1"
  LISTING="$PEEK_BODY"
  top="$(walk_json top "$PEEK_BODY")"
  if [ "$PEEK_STATUS" = 200 ] && [ "$(member_of "$top" "$2")" = A ]; then return 0; fi
  fail "$1 could not be read as a JSON object with an array '$2': status $PEEK_STATUS, ${PEEK_BODY:0:200}"
  LISTING="unreadable"
}

# read_store: the whole store, the items and the fields the demo lists, into SNAP_NOW.
read_store() {
  local items
  read_listing /api/v1/items items
  items="$LISTING"
  read_listing /api/v1/fields fields
  SNAP_NOW="$items"$'\n'"$LISTING"
}

# store_state: the whole store into STORE (for expect_store_unchanged).
store_state() {
  read_store
  STORE="$SNAP_NOW"
}

# expect_store_unchanged <state from store_state>: the whole store is the same as before, byte for byte, and readable.
expect_store_unchanged() {
  asserted
  store_state
  [ "$STORE" = "$1" ] || fail "the store changed: before ${1:0:200}, after ${STORE:0:200}"
}

# item_count: how many items the store holds now (the failure of an unreadable store survives the $(...) it runs in).
item_count() {
  read_listing /api/v1/items items
  grep -o '"id":"' <<< "$LISTING" | wc -l | tr -d ' '
}

# rpc <id> <method> <params json>: a JSON-RPC call on /mcp as the demo's caller; RPC_ID is what the answer must echo.
rpc() {
  RPC_ID="$1"
  api POST /mcp -H "$JSON" -H "$TOKEN" -d "{\"jsonrpc\":\"2.0\",\"id\":$1,\"method\":\"$2\",\"params\":$3}"
}

# rpc_kind: how the answer just received counts as a tool call: error (an HTTP 4xx or 5xx, a JSON-RPC error, a result
# with isError true), ok (a 200 answer with a result object), or invalid (anything else, which is neither).
rpc_kind() {
  local top
  if is_refusal "$STATUS"; then echo error; return; fi
  [ "$STATUS" = 200 ] || { echo invalid; return; }
  top="$(walk_json top "$BODY")"
  if [[ "$top" == '!MALFORMED'* ]]; then echo invalid
  elif [ -n "$(member_of "$top" error)" ] || [ "$(member_of "$top" result.isError)" = L:true ]; then echo error
  elif [ "$(member_of "$top" result)" = O ]; then echo ok
  else echo invalid; fi
}

# tool_call <id> <tool> <arguments json>: tools/call; the tool, how the answer counts (rpc_kind) and the class of the
# case go to tools-hit.tsv (coverage.sh wants an accepted, a refused and a security call per tool).
tool_call() {
  rpc "$1" tools/call "{\"name\":\"$2\",\"arguments\":$3}"
  printf '%s\t%s\t%s\n' "$2" "$(rpc_kind)" "$CASE_CLASS" >> "$RESULTS/tools-hit.tsv" ||
    run_error "cannot write $RESULTS/tools-hit.tsv"
}

# expect_rpc_answer: an HTTP 200 answer that is one strict JSON object whose own jsonrpc is "2.0" and whose own id
# is the id of the call that was just sent (members of nested objects do not count). Sets RPC_TOP.
expect_rpc_answer() {
  expect_status 200
  asserted
  RPC_TOP="$(walk_json top "$BODY")"
  if [[ "$RPC_TOP" == '!MALFORMED'* || -z "$RPC_TOP" ]]; then
    fail "the answer is not one strict JSON object: ${RPC_TOP:-empty}; body: ${BODY:0:200}"
    return
  fi
  [ "$(member_of "$RPC_TOP" jsonrpc)" = 'S:2.0' ] ||
    fail "the top-level jsonrpc is not \"2.0\": $(member_of "$RPC_TOP" jsonrpc)"
  [ "$(member_of "$RPC_TOP" id)" = "L:$RPC_ID" ] || fail "the top-level id is not $RPC_ID: $(member_of "$RPC_TOP" id)"
}

# The three shapes of an answer on /mcp: a tool result, a tool error (an HTTP 200 saying isError), a JSON-RPC error.
expect_tool_ok() {
  expect_rpc_answer
  [ "$(member_of "$RPC_TOP" result)" = O ] || fail "no top-level result object"
  [ -z "$(member_of "$RPC_TOP" error)" ] || fail "a top-level error member"
  case "$(member_of "$RPC_TOP" result.isError)" in '' | L:false) ;; *) fail "result.isError is set" ;; esac
}

expect_tool_error() {
  expect_rpc_answer
  [ "$(member_of "$RPC_TOP" result.isError)" = L:true ] || fail "no result.isError true in the answer"
  refusal_check
}

# expect_rpc_error <code>
expect_rpc_error() {
  expect_rpc_answer
  [ "$(member_of "$RPC_TOP" error.code)" = "L:$1" ] ||
    fail "the error code is not $1: $(member_of "$RPC_TOP" error.code)"
  refusal_check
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

# walk_json <operations|secured|tools|top> <json>: what jsonwalk.awk finds in the document ("!MALFORMED ..." when it is
# not one strict JSON object).
walk_json() { printf '%s' "$2" | awk -v mode="$1" -f "$SUITE_DIR/jsonwalk.awk"; }

# require_snapshot <prefix>: the response just read is an HTTP 200 whose body starts as given and is one strict object.
require_snapshot() {
  if [ "$STATUS" = 200 ] && [[ "$BODY" == "$1"* ]] && [[ "$(walk_json top "$BODY")" != '!MALFORMED'* ]]; then
    return 0
  fi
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
