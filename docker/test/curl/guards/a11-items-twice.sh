#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A11, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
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
FAKE_B["POST /api/v1/items"]='{"id":"abc"}'
FAKE_MUTATE_ON="POST /api/v1/items"
FAKE_B["MUT GET /api/v1/items"]='{"items":null,"items":[{"id":"abc"}]}'
begin R3 P UC-002.S1 'contradictory items properties'
api POST /api/v1/items
expect_status 200
n="$(item_count)"
[ "$n" = 1 ] || fail "expected one item, got $n"
finish > "$D/output"
if grep -q '^PASS R3 P ' "$D/output"; then
  cat "$D/output"
  printf 'item_count=%s\n' "$n"
  echo 'ARTIFACT-A11 FAIL: item_count accepted a listing containing contradictory items properties'
  exit 1
fi
if grep -q '^FAIL R3 P ' "$D/output"; then
  echo 'ARTIFACT-A11 OK'
  exit 0
fi
echo 'ARTIFACT-A11 ERROR: no case verdict' >&2
exit 2
