#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A09, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
trap 'rm -rf -- "$D"' EXIT
export TMPDIR="$D"
mkdir "$D/harness" || exit 2
for f in cyclomatic.awk cyclomatic-selftest.sh selftest-lib.sh lib.sh proc.sh jsonwalk.sh jsonwalk.awk cs-strip.awk; do
  cp "$H/$f" "$D/harness/$f" || exit 2
done
if ! bash "$D/harness/cyclomatic-selftest.sh" > "$D/control.log" 2>&1; then
  cat "$D/control.log" >&2
  echo 'ARTIFACT-A09 ERROR: original cyclomatic self-test failed' >&2
  exit 2
fi
{
  printf '%s\n' 'function f(x) {'
  for i in {1..10}; do
    printf ' if\t(x == %s) x++\n' "$i"
  done
  printf '%s\n' '}'
} > "$D/harness/planted.awk"
if ! awk -f "$D/harness/planted.awk" </dev/null; then
  echo 'ARTIFACT-A09 ERROR: planted AWK is invalid' >&2
  exit 2
fi
status=0
bash "$D/harness/cyclomatic-selftest.sh" > "$D/planted.log" 2>&1 || status=$?
if [ "$status" -eq 0 ]; then
  cat "$D/planted.log"
  awk -f "$D/harness/cyclomatic.awk" "$D/harness/planted.awk"
  echo 'ARTIFACT-A09 FAIL: cyclomatic self-test accepted a function with complexity 11'
  exit 1
fi
if [ "$status" -eq 1 ]; then
  echo 'ARTIFACT-A09 OK'
  exit 0
fi
cat "$D/planted.log" >&2
echo 'ARTIFACT-A09 ERROR: unexpected self-test exit status' >&2
exit 2
