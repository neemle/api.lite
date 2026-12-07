#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A10, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
trap 'rm -rf -- "$D"' EXIT
mkdir "$D/scratch" || exit 2
export TMPDIR="$D/scratch"
source "$H/selftest-lib.sh" || exit 2
case_control_local() {
  begin R1 P UC-002.S1 'temporary resource control'
  api GET /api/v1/items
  expect_status 200
  finish
}
t_case 'temporary resource control' 'PASS R1 P' present case_control_local > "$D/output"
if [ "$FAILED_TESTS" -ne 0 ]; then
  cat "$D/output" >&2
  echo 'ARTIFACT-A10 ERROR: control self-test failed' >&2
  exit 2
fi
remaining="$(find "$TMPDIR" -mindepth 1 -maxdepth 1 -type d | wc -l)"
if [ "$remaining" -ne 0 ]; then
  cat "$D/output"
  printf 'Retained temporary directories: %s\n' "$remaining"
  echo 'ARTIFACT-A10 FAIL: successful self-test leaked temporary directories'
  exit 1
fi
echo 'ARTIFACT-A10 OK'
exit 0
