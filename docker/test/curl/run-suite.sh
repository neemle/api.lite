#!/usr/bin/env bash
# The stage-3 curl suite (docs/testing.md, "The curl suite"), run by docker/test/stage.sh inside the test container as
# step "suite", after the step that builds the demo:
#
#   run-suite.sh <results folder>
#
# It removes what an earlier run left in <results folder>, refuses to start when something already answers on the
# demo's port, starts the demo the stage built (demo/bin/Release/net10.0/ApiLiteDemo.dll, the dev/runtime build, not
# AOT; it listens on 127.0.0.1:5088), waits until that process, and no other, holds that exact address and answers
# /openapi.json with 200, runs every case of the cases-*.sh files against it with curl, writes what the coverage
# check needs (the served /openapi.json and tools/list, each into a fresh file by a checked write; the case log and
# the names of the case functions) into <results folder>, stops the demo and runs coverage.sh check, whose report goes
# into coverage.log. Exit status 0 only when every case passed, every case function ran and logged once, nothing
# else went wrong (a file that could not be written, coverage.log included) and the coverage check found no problem.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
readonly here repo
results="${1:?usage: run-suite.sh <results folder>}"
readonly results
readonly demo_folder="$repo/demo/bin/Release/net10.0"
readonly startup_seconds=30
DEMO_PID=""

# shellcheck source=docker/test/curl/lib.sh
source "$here/lib.sh"
# shellcheck source=docker/test/curl/proc.sh
source "$here/proc.sh"
for file in cases-items cases-fields cases-documents cases-mcp; do
  # shellcheck source=/dev/null
  source "$here/$file.sh"
done

start_demo() {
  [ -f "$demo_folder/ApiLiteDemo.dll" ] || { echo "run-suite: the demo is not built (no $demo_folder)" >&2; exit 2; }
  if answers_http; then
    echo "run-suite: something already answers on $BASE; the suite would test that, not its own demo" >&2
    exit 2
  fi
  # ASPNETCORE_URLS is set to the address the suite probes, so an inherited value can never move the port.
  (cd "$demo_folder" && ASPNETCORE_URLS="$BASE" exec dotnet ApiLiteDemo.dll) > "$results/demo-server.log" 2>&1 &
  DEMO_PID=$!
}

stop_demo() {
  [ -z "$DEMO_PID" ] || kill "$DEMO_PID" 2> /dev/null || true
  [ -z "$DEMO_PID" ] || wait "$DEMO_PID" 2> /dev/null || true
  DEMO_PID=""
}

cleanup() {
  stop_demo
  [ -z "$WORK" ] || rm -rf "$WORK"
}

# keep_documents: the two documents the coverage check compares with the inventory, as the demo serves them now; each
# must be an HTTP 200 answer of the right shape, or the run fails.
keep_documents() {
  send GET /openapi.json
  require_snapshot '{"openapi":"3.0.3"' || return 1
  write_file "$results/openapi.json" "$BODY" || return 1
  rpc 1 tools/list '{}'
  expect_status 200
  require_snapshot '{"jsonrpc":"2.0","id":1,"result":{"tools":[' || return 1
  write_file "$results/tools-list.json" "$BODY" || return 1
}

# run_coverage: coverage.sh over what the run kept, its report into coverage.log (a fresh file: init_suite removed the
# old one); sets coverage_status, and a log that cannot be written is a run error.
run_coverage() {
  local statuses
  bash "$here/coverage.sh" check "$here" "$results" "$results/openapi.json" "$repo/demo" | tee "$results/coverage.log"
  statuses=("${PIPESTATUS[@]}")
  coverage_status="${statuses[0]}"
  [ "${statuses[1]}" -eq 0 ] || run_error "cannot write $results/coverage.log"
}

trap cleanup EXIT
init_suite "$results" || exit 2
start_demo
wait_ready "$DEMO_PID" "$startup_seconds" /proc || { cat "$results/demo-server.log"; exit 1; }
snapshot_openapi || exit 1
run_cases "${CASES_ITEMS[@]}" "${CASES_FIELDS[@]}" "${CASES_DOCUMENTS[@]}" "${CASES_MCP[@]}"
keep_documents || exit 1
stop_demo
echo "--- $(wc -l < "$results/cases.tsv" | tr -d ' ') cases run, $FAILED_CASES failed, $RUN_ERRORS run error(s)"
coverage_status=1
run_coverage
suite_status "$coverage_status"
