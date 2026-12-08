#!/usr/bin/env bash
# The stage-3 curl suite against a demo that something else started (stages 6 and 7, docs/testing.md), run by
# docker/test/stage.sh inside the test container as step "suite":
#
#   SUITE_BASE=<url> run-remote.sh <results folder>
#
# The cases, the harness and the coverage check are the ones run-suite.sh uses, unchanged; only the start differs: no
# demo is started or stopped here. The target is the production image (stage 6) or the root-compose stack (stage 7),
# which docker/test/run.sh started and whose network the test container shares. The suite waits (30 s) until one
# transfer of GET /openapi.json succeeds with exactly 200, keeps the served /openapi.json and tools/list as they were
# before any case, runs every case, and runs coverage.sh check. Exit status 0 only when every case passed, every case
# function ran and logged once, nothing else went wrong and the coverage check found no problem.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
readonly here repo
results="${1:?usage: SUITE_BASE=<url> run-remote.sh <results folder>}"
readonly results
: "${SUITE_BASE:?run-remote: SUITE_BASE, the url of the demo to test, is not set}"
readonly startup_seconds=30

# shellcheck source=docker/test/curl/lib.sh
source "$here/lib.sh"
# shellcheck source=docker/test/curl/proc.sh
source "$here/proc.sh"
for file in cases-items cases-fields cases-documents cases-mcp; do
  # shellcheck source=/dev/null
  source "$here/$file.sh"
done

# wait_answer <seconds>: within that time the target answers GET /openapi.json with 200 (answer_200).
wait_answer() {
  SECONDS=0
  while [ "$SECONDS" -lt "$1" ]; do
    ! answer_200 || return 0
    sleep 0.5
  done
  echo "run-remote: $BASE did not answer 200 on /openapi.json within $1 s"
  return 1
}

# run_coverage: coverage.sh over what the run kept, its report into coverage.log; sets coverage_status, and a log that
# cannot be written is a run error.
run_coverage() {
  local statuses
  bash "$here/coverage.sh" check "$here" "$results" "$results/openapi.json" "$repo/demo" | tee "$results/coverage.log"
  statuses=("${PIPESTATUS[@]}")
  coverage_status="${statuses[0]}"
  [ "${statuses[1]}" -eq 0 ] || run_error "cannot write $results/coverage.log"
}

trap '[ -z "$WORK" ] || rm -rf "$WORK"' EXIT
init_suite "$results" || exit 2
echo "--- the target: $BASE"
wait_answer "$startup_seconds" || exit 1
snapshot_documents || exit 1
run_cases "${CASES_ITEMS[@]}" "${CASES_FIELDS[@]}" "${CASES_DOCUMENTS[@]}" "${CASES_MCP[@]}"
echo "--- $(wc -l < "$results/cases.tsv" | tr -d ' ') cases run, $FAILED_CASES failed, $RUN_ERRORS run error(s)"
coverage_status=1
run_coverage
suite_status "$coverage_status"
