#!/usr/bin/env bash
# Provenance: APIL-13 FULL round 1, T1.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

mkdir -p "$fixture/repo/docker/test"
mkdir -p "$fixture/outside/test-results/unit"
cp "$repo/docker/test/run.sh" "$fixture/repo/docker/test/run.sh"
cp "$repo/docker/test/output-dirs.sh" "$fixture/repo/docker/test/output-dirs.sh"
ln -s "$fixture/outside" "$fixture/repo/.dev-temp"
printf 'keep\n' > "$fixture/outside/test-results/unit/sentinel"

# No Docker operations occur. All actual filesystem effects stay in fixture.
docker() { return 0; }
export -f docker

set +e
bash "$fixture/repo/docker/test/run.sh" unit 2> "$fixture/run.err"
status=$?
set -e
cat "$fixture/run.err" >&2

if [ ! -f "$fixture/outside/test-results/unit/sentinel" ]; then
  echo "FAIL: cleanup deleted data through .dev-temp's symlink." >&2
  exit 1
fi
if [ "$status" -eq 0 ]; then
  echo "FAIL: runner accepted an output path outside its repository." >&2
  exit 1
fi
# The refusal is the intended one: a link where an output folder belongs, not a script that died on something else.
if ! grep -qF 'run.sh: refused: .dev-temp is a symbolic link' "$fixture/run.err"; then
  echo "FAIL: run.sh did not refuse .dev-temp as a symbolic link; it said: $(cat "$fixture/run.err")" >&2
  exit 1
fi
echo "PASS apil13-result-boundary: run.sh refused an output path outside its repository and deleted nothing"
