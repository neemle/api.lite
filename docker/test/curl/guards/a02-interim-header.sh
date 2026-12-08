#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A02, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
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
FAKE_S["DELETE /api/v1/items"]=405
FAKE_HEADERS=$'HTTP/1.1 103 Early Hints\r\n'
FAKE_HEADERS+=$'Allow: GET, POST\r\n\r\n'
FAKE_HEADERS+=$'HTTP/1.1 405 Method Not Allowed\r\n'
FAKE_HEADERS+=$'Content-Length: 0\r\n\r\n'
begin R1 N UC-001.AC1 'final response lacks Allow'
api DELETE /api/v1/items
expect_status 405
expect_header allow 'GET, POST'
finish > "$D/output"
if grep -q '^PASS R1 N ' "$D/output"; then
  echo 'ARTIFACT-A02 FAIL: an interim response satisfied a final-response header assertion'
  exit 1
fi
if grep -q '^FAIL R1 N ' "$D/output"; then
  echo 'ARTIFACT-A02 OK'
  exit 0
fi
echo 'ARTIFACT-A02 ERROR: no case verdict' >&2
exit 2
