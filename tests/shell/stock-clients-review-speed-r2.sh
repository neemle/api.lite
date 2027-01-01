#!/usr/bin/env bash
# Provenance: APIL-243, section 803 FULL, round 2. Reviewer-authored; only this comment was added.
set -euo pipefail

[ "$EUID" -ne 0 ] || exit 2

fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
export STATE="$fixture/state"

cat > "$fixture/docker" <<'FAKE'
#!/usr/bin/env bash
set -eu
case "$*" in
  *State.Running*)
    if [ ! -e "$STATE" ]; then
      : > "$STATE"
      echo true
    else
      # The client is still running when this inspection starts.
      # It finishes successfully after the deadline.
      sleep 3
      echo false
    fi
    ;;
  *State.ExitCode*) echo 0 ;;
  *) exit 2 ;;
esac
FAKE
chmod +x "$fixture/docker"
export PATH="$fixture:$PATH"

source /src/docker/test/prod-target.sh
client_deadline_seconds=2

status="$(client_status planted)"

if [ "$status" != timeout ]; then
  echo "FAIL: late completion received status '$status', expected timeout" >&2
  exit 1
fi

echo "PASS: late completion exceeded the deadline"
