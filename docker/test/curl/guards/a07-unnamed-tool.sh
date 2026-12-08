#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A07, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
trap 'rm -rf -- "$D"' EXIT
export TMPDIR="$D"
source <(sed -n '/^fixture() {$/,/^}$/p' "$H/coverage-selftest.sh")
declare -F fixture > /dev/null || exit 2
fixture "$D"
check() {
  bash "$H/coverage.sh" check "$D/suite" "$D/results" "$D/openapi.json" "$D/demo"
}
if ! check > "$D/control.log" 2>&1; then
  cat "$D/control.log" >&2
  echo 'ARTIFACT-A07 ERROR: clean fixture failed' >&2
  exit 2
fi
printf '%s' '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},{}]}}' > "$D/results/tools-list.json"
status=0
check > "$D/planted.log" 2>&1 || status=$?
if [ "$status" -eq 0 ]; then
  cat "$D/planted.log"
  echo 'ARTIFACT-A07 FAIL: tools/list contained an unnamed descriptor but coverage passed'
  exit 1
fi
if [ "$status" -eq 1 ]; then
  echo 'ARTIFACT-A07 OK'
  exit 0
fi
cat "$D/planted.log" >&2
echo 'ARTIFACT-A07 ERROR: unexpected coverage exit status' >&2
exit 2
