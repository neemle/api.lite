#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 1, F1 (reviewer-proposed, placed unchanged).
set -euo pipefail
[ "$EUID" -ne 0 ] || exit 2

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

mkdir -p "$fixture/repo/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" \
  "$fixture/repo/docker/test/"
stage="$fixture/repo/docker/test/stage.sh"

dotnet() { printf 'fake dotnet output\n'; }
export -f dotnet

bash "$stage" prepare unit >/dev/null
printf 'must survive\n' > "$fixture/outside"
ln -s "$fixture/outside" \
  "$fixture/repo/.dev-temp/test-results/unit/sdk-info.log"

bash "$stage" sdk unit >/dev/null 2>&1 || true
if [ "$(cat "$fixture/outside")" != 'must survive' ]; then
  echo 'FAIL: sdk followed a log symlink and overwrote its target' >&2
  exit 1
fi
echo 'PASS: sdk did not overwrite the symlink target'
