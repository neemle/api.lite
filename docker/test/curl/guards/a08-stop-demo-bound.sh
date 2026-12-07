#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A08, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
pid=""
guard=""
cleanup_artifact() {
  if [ -n "$pid" ]; then
    kill -KILL "$pid" 2>/dev/null || true
    wait "$pid" 2>/dev/null || true
  fi
  if [ -n "$guard" ]; then
    wait "$guard" 2>/dev/null || true
  fi
  rm -rf -- "$D"
}
trap cleanup_artifact EXIT
export TMPDIR="$D"
source <(sed -n '/^stop_demo() {$/,/^}$/p' "$H/run-suite.sh")
declare -F stop_demo > /dev/null || exit 2
bash -c '
trap "" TERM
printf ready > "$1/ready"
exec sleep 60
' _ "$D" &
pid=$!
DEMO_PID="$pid"
for i in {1..100}; do
  [ ! -f "$D/ready" ] || break
  sleep 0.02
done
if [ ! -f "$D/ready" ]; then
  echo 'ARTIFACT-A08 ERROR: child did not initialize' >&2
  exit 2
fi
(
  sleep 3
  if [ ! -f "$D/returned" ] && kill -0 "$pid" 2>/dev/null; then
    : > "$D/watchdog-needed"
    kill -KILL "$pid" 2>/dev/null || true
  fi
) &
guard=$!
stop_demo
: > "$D/returned"
if kill -0 "$pid" 2>/dev/null; then
  : > "$D/child-still-running"
  kill -KILL "$pid" 2>/dev/null || true
fi
wait "$pid" 2>/dev/null || true
wait "$guard" 2>/dev/null || true
pid=""
guard=""
if [ -f "$D/watchdog-needed" ]; then
  echo 'ARTIFACT-A08 FAIL: stop_demo required an external watchdog to terminate its child'
  exit 1
fi
if [ -f "$D/child-still-running" ]; then
  echo 'ARTIFACT-A08 FAIL: stop_demo returned without terminating its child'
  exit 1
fi
echo 'ARTIFACT-A08 OK'
exit 0
