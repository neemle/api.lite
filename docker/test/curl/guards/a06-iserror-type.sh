#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A06, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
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
FAKE_B["POST /mcp"]='{"jsonrpc":"2.0","id":1,"result":{"isError":"true"}}'
begin R9 P UC-009.S2 'invalid isError type'
tool_call 1 items.get '{}'
expect_status 200
finish > "$D/output"
kind="$(cut -f2 "$RESULTS/tools-hit.tsv")"
case "$kind" in
  ok|error)
    cat "$D/output"
    cat "$RESULTS/tools-hit.tsv"
    echo 'ARTIFACT-A06 FAIL: a malformed isError member was classified as a valid tool outcome'
    exit 1
    ;;
  invalid)
    echo 'ARTIFACT-A06 OK'
    exit 0
    ;;
  *)
    echo 'ARTIFACT-A06 ERROR: unexpected tool classification' >&2
    exit 2
    ;;
esac
