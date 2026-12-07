#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A01, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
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
FAKE_B["POST /mcp"]='{"jsonrpc":"2.0","id":1,"id":9,"result":{}}'
begin R9 P UC-008.S2 'conflicting escaped RPC identifier'
rpc 1 ping '{}'
expect_tool_ok
finish > "$D/output"
if grep -q '^PASS R9 P ' "$D/output"; then
  echo 'ARTIFACT-A01 FAIL: conflicting decoded JSON-RPC identifiers were accepted'
  exit 1
fi
if grep -q '^FAIL R9 P ' "$D/output"; then
  echo 'ARTIFACT-A01 OK'
  exit 0
fi
echo 'ARTIFACT-A01 ERROR: no case verdict' >&2
exit 2
