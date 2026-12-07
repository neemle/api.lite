#!/usr/bin/env bash
# The harness of the stage-3 curl suite (docs/testing.md, "The curl suite"). Sourced by run-suite.sh, by the
# cases-*.sh files and by the self-tests; it runs nothing by itself.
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
# may use another verb on the route's path, which is how a verb refusal is shown); a refused request changed the whole
# store; the store cannot be read as strict JSON; an assertion failed; a failure was recorded inside a subshell (a
# $(...) that calls a function which fails).
# Every request, whichever helper sends it (api or send), is wrapped by exchange: the whole store (items and fields) is
# read before it, and when the answer is a refusal (status 4xx or 5xx) it is read again and must be byte for byte the
# same; a tool error (isError) or JSON-RPC error answer is checked the same way by expect_tool_error/expect_rpc_error.
# Requests a case sends to get ready or to look (an item to read, the store before and after) go through send, which
# records nothing, so preparation never counts as coverage.
#
# snapshot_documents keeps the documents the coverage check reads before any case runs; whatever fails while it does,
# including what was recorded outside a case, is printed and fails the run (outside_case_failures).
#
# A case is open from begin to finish. Its state (idle, open, closed) is kept in a file of the scratch folder, so that a
# subshell sees and changes the same state as the shell that runs the case. What breaks the life of a case is a run
# error: a begin while a case is open (its failed checks would be lost), a finish without an open case (it would write
# the data of the previous case again), a begin or finish in a subshell (the data of the case is not shared), a case
# function that ends with a case open, and what a case does after finish (an assertion, a request, a failure: the
# verdict is already written). A run error in a subshell goes to a journal that the main shell counts.
#
# run_cases runs the case functions, each once, and requires each to have appended exactly one line to cases.tsv (its
# fifth column names the function) and to have returned 0. It records the registered names in cases-expected.txt, which
# coverage.sh compares with the function names of cases.tsv.

SUITE_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly SUITE_DIR
# shellcheck source=docker/test/curl/jsonwalk.sh
source "$SUITE_DIR/jsonwalk.sh"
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
SNAPN=0
STORE=""
STATE=""
SNAP_BEFORE=""
SNAP_NOW=""
PEEK_STATUS=""
PEEK_BODY=""
PEEK_FILE=""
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
  WORK="$(mktemp -d)" || { echo "init_suite: cannot make the scratch folder" >&2; WORK=""; return 1; }
  MAIN_PID="$BASHPID"
  rm -f "$RESULTS/openapi.json" "$RESULTS/tools-list.json" "$RESULTS/cases-expected.txt" "$RESULTS/coverage.log"
  if ! { : > "$RESULTS/cases.tsv" && : > "$RESULTS/tools-hit.tsv" && : > "$WORK/subshell-fails" &&
    : > "$WORK/subshell-errors" && printf '%s\n' idle > "$WORK/case-state"; }; then
    echo "init_suite: cannot write in $RESULTS" >&2
    return 1
  fi
  FAILED_CASES=0
  RUN_ERRORS=0
  RAN_CASES=" "
  CASE_FN=""
}

# write_file <path> <content>: the file is replaced by a fresh one. The old file is removed first, so a write that fails
# never leaves old content to be read as new; mv -T refuses a directory in the way instead of moving the file into it;
# the file that is there afterwards is read back and must be the content, byte for byte. A failed write is a run error.
write_file() {
  rm -f "$1" "$1.new"
  if printf '%s' "$2" > "$1.new" && mv -T "$1.new" "$1" && [ -f "$1" ] && printf '%s' "$2" | cmp -s - "$1"; then
    return 0
  fi
  run_error "cannot write $1"
  return 1
}

# snapshot_documents: the two documents the coverage check compares with the inventory, as the demo serves them before
# any case ran (the very bytes the cases see: r8_document_is_static compares the document with the file of the first),
# kept in RESULTS; each must be an HTTP 200 answer of the right shape. Whatever fails while they are read, a refused
# document, a store that cannot be read, a file that cannot be written, is printed and gives status 1.
snapshot_documents() {
  local status=0
  collect_documents || status=1
  outside_case_failures || status=1
  return "$status"
}

collect_documents() {
  send GET /openapi.json
  require_snapshot '{"openapi":"3.0.3"' || return 1
  write_file "$RESULTS/openapi.json" "$BODY" || return 1
  OPENAPI_BEFORE="$RESULTS/openapi.json"
  rpc 1 tools/list '{}'
  expect_status 200
  require_snapshot '{"jsonrpc":"2.0","id":1,"result":{"tools":[' || return 1
  write_file "$RESULTS/tools-list.json" "$BODY"
}

# suite_status <coverage status>: 0 only when the coverage check passed, every case passed and nothing went wrong.
suite_status() { [ "$1" -eq 0 ] && [ "$FAILED_CASES" -eq 0 ] && [ "$RUN_ERRORS" -eq 0 ]; }

# outside_case_failures: failures recorded when no case is running (the documents the run keeps) are printed, cleared
# and make status 1; nothing recorded is status 0.
outside_case_failures() {
  local line
  collect_subshell_fails
  collect_subshell_errors
  [ "${#CASE_FAILS[@]}" -gt 0 ] || return 0
  for line in "${CASE_FAILS[@]}"; do echo "RUN-ERROR (outside a case) $line"; done
  CASE_FAILS=()
  UNCHECKED=""
  return 1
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

# transport <method> <path> [curl options]: one request, no store check (sets STATUS, BODY, BODY_FILE and HEADERS).
# STATUS is the number curl reports, or "curl failed: ..." when there was no HTTP answer. BODY_FILE holds the answer
# byte for byte and BODY is the same bytes (trailing newlines included); an answer with a NUL byte fails the case.
transport() {
  local method="$1" path="$2"
  shift 2
  SEQ=$((SEQ + 1))
  BODY_FILE="$WORK/body.$SEQ"
  rm -f "$WORK/headers"
  STATUS="$(curl -sS --max-time 20 --path-as-is -X "$method" -D "$WORK/headers" -o "$BODY_FILE" \
    -w '%{http_code}' "$@" "$BASE$path" 2> "$WORK/err")" || STATUS="curl failed: $(cat "$WORK/err")"
  BODY=""
  if [ -f "$BODY_FILE" ]; then
    tr -d '\000' < "$BODY_FILE" | cmp -s - "$BODY_FILE" || fail "the answer to $method $path holds a NUL byte"
    BODY="$(tr -d '\000' < "$BODY_FILE"; printf x)"
    BODY="${BODY%x}"
  fi
  HEADERS="$(final_headers "$WORK/headers")"
}

# final_headers <file of curl -D>: the header lines of the last response in it. An interim response (1xx) or a response
# that was followed has a block of its own, each starting with a status line; only the last block belongs to the answer
# whose status was read (a file with no status line is one block).
final_headers() {
  local last='/^HTTP\// { block = "" } { block = block $0 "\n" } END { printf "%s", block }'
  { tr -d '\r' < "$1" | awk "$last"; } 2> /dev/null || true
}

# exchange <method> <path> [curl options]: transport wrapped by the store check. The whole store is read first
# (SNAP_BEFORE); an answer with a status of 4xx or 5xx is a refusal, and the store must then be the same as before.
exchange() {
  read_store
  SNAP_BEFORE="$SNAP_NOW"
  transport "$@"
  if is_refusal "$STATUS"; then refusal_check; fi
}

# send <method> <path> [curl options]: a preparation or readback request, no record. It is refused while the status of
# a request of the case is unchecked, because it would overwrite the answer that still has to be checked.
send() {
  after_finish "a request"
  if [ -n "$UNCHECKED" ]; then
    fail "a request was sent before the status of '$UNCHECKED' was checked"
    UNCHECKED=""
  fi
  exchange "$@"
}

# api <method> <path> [curl options]: a request of the case. The previous request of the case must have had its status
# checked before the next one is sent.
api() {
  after_finish "a request"
  unchecked_to_failure
  REQS+=("$1 $2")
  UNCHECKED="$1 $2"
  exchange "$@"
}

unchecked_to_failure() {
  [ -z "$UNCHECKED" ] || fail "the status of '$UNCHECKED' was checked by no assertion"
  UNCHECKED=""
}

# begin <route> <P|N|S> <UC-###[.S#][,UC-###[.S#]...]> <text>
begin() {
  main_only begin
  ! case_is open || run_error "begin() of '$4' while the case '$CASE_TITLE' is still open: its failures would be lost"
  CASE_ROUTE="$1"
  CASE_CLASS="$2"
  set_case_state open
  CASE_FAILS=()
  REQS=()
  ASSERTS=0
  UNCHECKED=""
  SNAP_BEFORE=""
  : > "$WORK/subshell-fails" || run_error "cannot write the journal of failures in a subshell"
  local tags="" uc
  for uc in $(tr ',' ' ' <<< "$3"); do tags+="[$uc]"; done
  [ "$2" != S ] || tags="[SEC]$tags"
  CASE_TITLE="$tags $4"
}

# fail <text>: records a failure of the case. In a subshell (a $(...) that calls a function) the failure goes to a file
# that finish reads; if that file cannot be written the whole run is ended, so a failure is never lost.
fail() {
  if in_subshell; then
    printf '%s\n' "$*" >> "$WORK/subshell-fails" || kill -TERM "$MAIN_PID"
    return 0
  fi
  after_finish "a failure ($*)"
  CASE_FAILS+=("$*")
}

# after_finish <what>: the case is closed, so what it does now is lost: a run error naming it.
after_finish() {
  ! case_is closed || run_error "$1 after finish() of ${CASE_FN:-a case}: lost, the verdict is written"
}

# case_is <state>: the state of the case (idle, open or closed) is that; a file that cannot be read is no state.
case_is() {
  local state
  { IFS= read -r state < "$WORK/case-state"; } 2> /dev/null || state=unreadable
  [ "$state" = "$1" ]
}

set_case_state() {
  printf '%s\n' "$1" > "$WORK/case-state" || run_error "cannot write the state of the case"
}

# in_subshell: true in a subshell of the shell that runs the suite (init_suite noted it).
in_subshell() { [ -n "$WORK" ] && [ "$BASHPID" != "$MAIN_PID" ]; }

# main_only <function>: begin and finish keep the data of the case in variables; in a subshell it would be lost.
main_only() {
  ! in_subshell || run_error "$1() in a subshell: the data of the case is not shared with the shell that runs it"
}

collect_subshell_fails() {
  local line
  if [ ! -f "$WORK/subshell-fails" ]; then
    CASE_FAILS+=("the journal of failures in a subshell is missing")
    return 0
  fi
  while IFS= read -r line; do CASE_FAILS+=("(in a subshell) $line"); done < "$WORK/subshell-fails"
  : > "$WORK/subshell-fails" || run_error "cannot clear the journal of failures in a subshell"
}

# collect_subshell_errors: the run errors of subshells (the journal run_error writes there) are printed and counted by
# the main shell.
collect_subshell_errors() {
  local line
  in_subshell && return 0
  if [ ! -f "$WORK/subshell-errors" ]; then
    run_error "the journal of run errors in a subshell is missing"
    return 0
  fi
  while IFS= read -r line; do
    echo "RUN-ERROR (counted from a subshell) $line"
    RUN_ERRORS=$((RUN_ERRORS + 1))
  done < "$WORK/subshell-errors"
  : > "$WORK/subshell-errors" || run_error "cannot clear the journal of run errors in a subshell"
}

# asserted: every expect_* counts itself, so that a case that asserts nothing can be told from one that passed.
asserted() {
  after_finish "an assertion"
  ASSERTS=$((ASSERTS + 1))
}

# finish: the case's verdict (see the head of this file).
finish() {
  local req exact=no result=PASS reached=no
  main_only finish
  if ! case_is open; then
    run_error "finish() without an open case (${CASE_FN:-no case function}): nothing is written"
    return 0
  fi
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
  set_case_state closed
}

# run_error <text>: printed and counted. In a subshell the count would be lost, and a $(...) swallows the text, so the
# error also goes to a journal that collect_subshell_errors prints and counts; if that cannot be written the whole run
# is ended.
run_error() {
  echo "RUN-ERROR $*"
  if in_subshell; then
    printf '%s\n' "$*" >> "$WORK/subshell-errors" || kill -TERM "$MAIN_PID"
    return 0
  fi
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
    set_case_state idle
    before="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    "$fn" || run_error "$fn returned status $?"
    after="$(wc -l < "$RESULTS/cases.tsv" | tr -d ' ')"
    if [ $((after - before)) -ne 1 ]; then
      run_error "$fn appended $((after - before)) line(s) to cases.tsv, expected 1"
    elif case_is open; then
      run_error "$fn left its case open: no finish() ended it"
    fi
    [ ! -s "$WORK/subshell-fails" ] || run_error "$fn recorded a failure in a subshell after finish(): lost"
    collect_subshell_errors
  done
  CASE_FN=""
}

# is_refusal <status>: a refusal is an HTTP status of 4xx or 5xx.
is_refusal() { [[ "$1" =~ ^[45][0-9][0-9]$ ]]; }

# refusal_check: the request just refused must not have changed the store (the whole store: items and fields), byte for
# byte.
refusal_check() {
  read_store
  cmp -s "$SNAP_BEFORE" "$SNAP_NOW" ||
    fail "the refused request changed the store: before $(head -c 200 "$SNAP_BEFORE")" \
      "after $(head -c 200 "$SNAP_NOW")"
}

expect_status() {
  asserted
  UNCHECKED=""
  [ "$STATUS" = "$1" ] || fail "status $STATUS, expected $1; body: ${BODY:0:300}"
}

# expect_body <text>: the answer is exactly that text, byte for byte (no trailing newline, no NUL).
expect_body() {
  asserted
  rm -f "$WORK/expected" 2> /dev/null && printf '%s' "$1" > "$WORK/expected" 2> /dev/null ||
    { fail "cannot write the expected body"; return; }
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

# expect_header <name> <extended regex>: the header is there and each of its values (an empty one too) is exactly the
# regex (so a value with a suffix, such as "GET, POST, PATCH" for "GET, POST", is refused); a case that allows
# parameters writes them in.
expect_header() {
  asserted
  local values value
  values="$(awk -F: -v n="$1" 'tolower($1) == tolower(n) {
    sub(/^[^:]*:[ \t]*/, ""); sub(/[ \t]+$/, ""); print "<" $0 ">" }' <<< "$HEADERS")"
  [ -n "$values" ] || { fail "header $1 is absent; headers: ${HEADERS//$'\n'/ | }"; return; }
  while IFS= read -r value; do
    value="${value#<}"
    value="${value%>}"
    [[ "$value" =~ ^($2)$ ]] || fail "header $1 is '$value', not exactly '$2'"
  done <<< "$values"
}

# expect_not_success: the request was refused with an HTTP status of 4xx or 5xx, whichever the application chose. A
# redirect and a transport failure (no HTTP answer) are no refusal. (The store check is part of exchange.)
expect_not_success() {
  asserted
  UNCHECKED=""
  is_refusal "$STATUS" || fail "status '$STATUS', expected a refusal status of 4xx or 5xx"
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

# peek <path>: a GET that is not a request of the case, has no store check and leaves STATUS, BODY, BODY_FILE and
# HEADERS as the case's last request left them; the answer is in PEEK_STATUS, PEEK_BODY and PEEK_FILE.
peek() {
  local status="$STATUS" body="$BODY" headers="$HEADERS" file="$BODY_FILE"
  transport GET "$1"
  PEEK_STATUS="$STATUS"
  PEEK_BODY="$BODY"
  PEEK_FILE="$BODY_FILE"
  STATUS="$status"
  BODY="$body"
  HEADERS="$headers"
  BODY_FILE="$file"
}

# member_of <walk output> <member>: the value the strict JSON walk (walk_json top) printed for that member, or nothing.
member_of() { awk -F'\t' -v m="$2" '$1 == m { print $2; exit }' <<< "$1"; }

# snap_listing <path> <member> <file>: appends one listing of the store to the file, byte for byte after a header line.
# It must be a 200 answer that is one strict JSON object whose <member> is an array; anything else fails the case, so
# an unreadable store is never taken for an empty one.
snap_listing() {
  local top
  peek "$1"
  top="$(walk_json top "$PEEK_BODY")"
  if [ "$PEEK_STATUS" = 200 ] && [ "$(member_of "$top" "$2")" = A ]; then
    { printf '== %s\n' "$1"; cat "$PEEK_FILE"; printf '\n'; } >> "$3" && return 0
  fi
  fail "$1 could not be read as a JSON object with an array '$2': status $PEEK_STATUS, ${PEEK_BODY:0:200}"
  printf '== %s unreadable\n' "$1" >> "$3"
}

# read_store: the whole store, the items and the fields the demo lists, into a new file named by SNAP_NOW.
read_store() {
  SNAPN=$((SNAPN + 1))
  SNAP_NOW="$WORK/snap.$SNAPN"
  : > "$SNAP_NOW" || fail "cannot write the snapshot $SNAP_NOW"
  snap_listing /api/v1/items items "$SNAP_NOW"
  snap_listing /api/v1/fields fields "$SNAP_NOW"
}

# store_state: the whole store into a file named by STORE (for expect_store_unchanged).
store_state() {
  read_store
  STORE="$SNAP_NOW"
}

# expect_store_unchanged <state from store_state>: the whole store is the same as before, byte for byte, and readable.
expect_store_unchanged() {
  asserted
  store_state
  cmp -s "$1" "$STORE" ||
    fail "the store changed: before $(head -c 200 "$1" 2> /dev/null), after $(head -c 200 "$STORE")"
}

# item_count: how many items the store holds now, counted by the JSON reader (the failure of an unreadable store
# survives the $(...) this runs in).
item_count() {
  local n
  peek /api/v1/items
  n="$(walk_json count "$PEEK_BODY")"
  if [ "$PEEK_STATUS" = 200 ] && [[ "$n" =~ ^[0-9]+$ ]]; then
    echo "$n"
    return 0
  fi
  fail "/api/v1/items could not be counted: status $PEEK_STATUS, ${PEEK_BODY:0:200}"
  echo 0
}

# rpc <id> <method> <params json>: a JSON-RPC call on /mcp as the demo's caller; RPC_ID is what the answer must echo.
rpc() {
  RPC_ID="$1"
  api POST /mcp -H "$JSON" -H "$TOKEN" -d "{\"jsonrpc\":\"2.0\",\"id\":$1,\"method\":\"$2\",\"params\":$3}"
}

# rpc_answer_of <walk output>: status 0 when it is the answer to the call RPC_ID: jsonrpc "2.0", that id, and exactly
# one of result and error, each an object.
rpc_answer_of() {
  local top="$1" res err
  res="$(member_of "$top" result)"
  err="$(member_of "$top" error)"
  [[ "$top" != '!MALFORMED'* ]] && [ "$(member_of "$top" jsonrpc)" = 'S:2.0' ] &&
    [ "$(member_of "$top" id)" = "L:$RPC_ID" ] || return 1
  if [ "$res" = O ] && [ -z "$err" ]; then return 0; fi
  [ "$err" = O ] && [ -z "$res" ]
}

# is_error_of <walk output>: what the result of that answer says in isError, the one place that reads it: true, false
# (or absent), or bad (any other value: a string, a number, null, an array, an object).
is_error_of() {
  case "$(member_of "$1" result.isError)" in
    '' | L:false) echo false ;;
    L:true) echo true ;;
    *) echo bad ;;
  esac
}

# rpc_kind: how the answer just received counts as a tool call: error (an HTTP 4xx or 5xx, a JSON-RPC error, a result
# with isError true), ok (a 200 answer to that call with a result and isError false or absent), or invalid (anything
# else, which is neither).
rpc_kind() {
  local top
  if is_refusal "$STATUS"; then echo error; return; fi
  [ "$STATUS" = 200 ] || { echo invalid; return; }
  top="$(walk_json top "$BODY")"
  if ! rpc_answer_of "$top"; then echo invalid
  elif [ -n "$(member_of "$top" error)" ]; then echo error
  else
    case "$(is_error_of "$top")" in true) echo error ;; false) echo ok ;; *) echo invalid ;; esac
  fi
}

# tool_call <id> <tool> <arguments json>: tools/call; the tool, how the answer counts (rpc_kind) and the class of the
# case go to tools-hit.tsv (coverage.sh wants an accepted, a refused and a security call per tool).
tool_call() {
  rpc "$1" tools/call "{\"name\":\"$2\",\"arguments\":$3}"
  printf '%s\t%s\t%s\n' "$2" "$(rpc_kind)" "$CASE_CLASS" >> "$RESULTS/tools-hit.tsv" ||
    run_error "cannot write $RESULTS/tools-hit.tsv"
}

# expect_rpc_answer: an HTTP 200 answer that is one strict JSON object whose own jsonrpc is "2.0" and whose own id is
# the id of the call that was just sent (members of nested objects do not count), with exactly one of result and error.
# Sets RPC_TOP.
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
  if [ -n "$(member_of "$RPC_TOP" result)" ] && [ -n "$(member_of "$RPC_TOP" error)" ]; then
    fail "the answer holds both a result and an error"
  elif [ -z "$(member_of "$RPC_TOP" result)" ] && [ -z "$(member_of "$RPC_TOP" error)" ]; then
    fail "the answer holds neither a result nor an error"
  fi
  local res err
  res="$(member_of "$RPC_TOP" result)"
  err="$(member_of "$RPC_TOP" error)"
  [[ "$res" == '' || "$res" == O ]] && [[ "$err" == '' || "$err" == O ]] ||
    fail "the result or the error of the answer is not an object"
}

# The three shapes of an answer on /mcp: a tool result, a tool error (an HTTP 200 saying isError), a JSON-RPC error.
expect_tool_ok() {
  expect_rpc_answer
  [ "$(member_of "$RPC_TOP" result)" = O ] || fail "no top-level result object"
  [ -z "$(member_of "$RPC_TOP" error)" ] || fail "a top-level error member"
  [ "$(is_error_of "$RPC_TOP")" = false ] || fail "result.isError is set"
}

expect_tool_error() {
  expect_rpc_answer
  [ "$(is_error_of "$RPC_TOP")" = true ] || fail "no result.isError true in the answer"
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

# walk_json <operations|secured|tools|top|count> <json>: what jsonwalk.awk finds in the document ("!MALFORMED ..."
# when it is not one strict JSON object, or when the reader could not run).
walk_json() { printf '%s' "$2" | json_walk "$1"; }

# require_snapshot <prefix>: the response just read is an HTTP 200 whose body starts as given and is one strict object.
require_snapshot() {
  local top
  top="$(walk_json top "$BODY")"
  if [ "$STATUS" = 200 ] && [[ "$BODY" == "$1"* ]] && [ -n "$top" ] && [[ "$top" != '!MALFORMED'* ]]; then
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
