#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A05, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
trap 'rm -rf -- "$D"' EXIT
export TMPDIR="$D"
source "$H/selftest-lib.sh" || exit 2
fresh
case_late_failure() {
  begin R1 P UC-002.S1 'late assertion'
  api GET /api/v1/items
  expect_status 200
  finish
  # An additional assertion accidentally placed after finish.
  # The actual status is 200, so this assertion must fail.
  expect_status 500
}
run_cases case_late_failure > "$D/output"
if suite_status 0 &&
  awk -F '\t' '$3 == "PASS" { found=1 } END { exit !found }' "$RESULTS/cases.tsv"
then
  cat "$D/output"
  printf 'FAILED_CASES=%s RUN_ERRORS=%s\n' "$FAILED_CASES" "$RUN_ERRORS"
  echo 'ARTIFACT-A05 FAIL: a failed assertion after finish left the suite green'
  exit 1
fi
echo 'ARTIFACT-A05 OK'
exit 0
