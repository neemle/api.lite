#!/usr/bin/env bash
# The stage-3 curl suite (docs/testing.md, "The curl suite"), run by docker/test/stage.sh inside the test container as
# step "suite", after the step that builds the demo:
#
#   run-suite.sh <results folder>
#
# It starts the demo the stage built (demo/bin/Release/net10.0/ApiLiteDemo.dll, the dev/runtime build, not AOT) on
# 127.0.0.1:5088, waits until it answers, runs every case of the cases-*.sh files against it with curl, writes what the
# coverage check needs (the served /openapi.json, tools/list, the case log) into <results folder>, stops the demo and
# runs coverage.sh check. Exit status 0 only when every case passed and the coverage check found no problem.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
readonly here repo
results="${1:?usage: run-suite.sh <results folder>}"
readonly results
readonly demo_folder="$repo/demo/bin/Release/net10.0"
DEMO_PID=""

# shellcheck source=docker/test/curl/lib.sh
source "$here/lib.sh"
for file in cases-items cases-fields cases-documents cases-mcp; do
  # shellcheck source=/dev/null
  source "$here/$file.sh"
done

start_demo() {
  [ -f "$demo_folder/ApiLiteDemo.dll" ] || { echo "run-suite: the demo is not built (no $demo_folder)" >&2; exit 2; }
  (cd "$demo_folder" && exec dotnet ApiLiteDemo.dll) > "$results/demo-server.log" 2>&1 &
  DEMO_PID=$!
}

stop_demo() {
  [ -z "$DEMO_PID" ] || kill "$DEMO_PID" 2> /dev/null || true
  [ -z "$DEMO_PID" ] || wait "$DEMO_PID" 2> /dev/null || true
  DEMO_PID=""
}

# wait_ready: the demo answers on /openapi.json within 30 s, and has not exited.
wait_ready() {
  local i
  for i in $(seq 1 60); do
    if ! kill -0 "$DEMO_PID" 2> /dev/null; then
      echo "run-suite: the demo exited:" >&2
      cat "$results/demo-server.log" >&2
      return 1
    fi
    curl -s -o /dev/null --max-time 2 "$BASE/openapi.json" && return 0
    sleep 0.5
  done
  echo "run-suite: the demo did not answer on $BASE within 30 s" >&2
  return 1
}

run_cases() {
  local case_function
  for case_function in "$@"; do
    "$case_function"
  done
}

# keep_documents: the two documents the coverage check compares with the inventory, as the demo serves them now.
keep_documents() {
  send GET /openapi.json
  printf '%s' "$BODY" > "$results/openapi.json"
  rpc 1 tools/list '{}'
  printf '%s' "$BODY" > "$results/tools-list.json"
}

trap stop_demo EXIT
start_demo
wait_ready || exit 1
init_suite "$results"
snapshot_openapi || exit 1
run_cases "${CASES_ITEMS[@]}" "${CASES_FIELDS[@]}" "${CASES_DOCUMENTS[@]}" "${CASES_MCP[@]}"
keep_documents
stop_demo
echo "--- $(wc -l < "$results/cases.tsv" | tr -d ' ') cases run, $FAILED_CASES failed"
bash "$here/coverage.sh" check "$here" "$results" "$results/openapi.json" "$repo/demo" | tee "$results/coverage.log"
