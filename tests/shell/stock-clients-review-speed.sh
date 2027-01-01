#!/usr/bin/env bash
# Provenance: APIL-243, section 803 FULL, round 1. Reviewer-authored; only this comment was added.
set -euo pipefail

fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
export PATH="$fixture:$PATH"
export REVIEW_STATE="$fixture/state"

cat > "$fixture/docker" <<'FAKE'
#!/usr/bin/env bash
set -eu

case "$*" in
  *State.Running*)
    if [ ! -e "$REVIEW_STATE" ]; then
      sleep 2
      : > "$REVIEW_STATE"
      echo true
    else
      echo false
    fi
    ;;
  *State.ExitCode*) echo 0 ;;
  *) exit 2 ;;
esac
FAKE
chmod +x "$fixture/docker"

repo=/src
image=apilite-test:review
source /src/docker/test/prod-target.sh

client_deadline_seconds=1
status="$(client_status review-client)"

if [ "$status" != timeout ]; then
  echo "FAIL: client was still running after its deadline, received status $status" >&2
  exit 1
fi

echo "PASS: Docker inspection time counts toward the client deadline"
