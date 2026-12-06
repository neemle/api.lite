#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 1, F2 (reviewer-proposed, placed unchanged).
set -euo pipefail
[ "$EUID" -ne 0 ] || exit 2

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
export RECORD="$fixture/record"

docker() {
  case "$1" in
    info) printf '["name=seccomp,profile=builtin"]\n' ;;
    compose) printf '%s\n' "$APILITE_TEST_IMAGE" >> "$RECORD" ;;
  esac
  return 0
}
export -f docker

for parent in 3baaf99a090c5f87 ba6d4b35dee52934; do
  dir="$fixture/$parent/worktree/docker/test"
  mkdir -p "$dir"
  cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$dir/"
done

image_of() {
  : > "$RECORD"
  env -u CI bash "$1/docker/test/run.sh" unit >/dev/null 2>&1
  head -n 1 "$RECORD"
}

a="$(image_of "$fixture/3baaf99a090c5f87/worktree")"
b="$(image_of "$fixture/ba6d4b35dee52934/worktree")"
if [ "$a" = "$b" ]; then
  echo "FAIL: distinct worktrees share $a" >&2
  exit 1
fi
echo 'PASS: distinct worktrees have distinct tags'
