#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 1, F2 (reviewer-proposed, first placed unchanged), strengthened in round 2 (F13): two
# paths with the same CRC-32, the same length and the same folder name get two different tags. Each run must exit 0 and
# record a tag of the form apilite-test:<32 hex>-worktree, so a run that fails and records nothing cannot pass.
set -euo pipefail
[ "$EUID" -ne 0 ] || exit 2

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
# shellcheck source=tests/shell/lib/apil21-fake-docker.bash
source "$repo/tests/shell/lib/apil21-fake-docker.bash"

tags=()
for parent in 3baaf99a090c5f87 ba6d4b35dee52934; do
  make_repo "$fixture/$parent" worktree
  status=0
  run_sh "$made_repo" unset unit || status=$?
  if [ "$status" -ne 0 ]; then
    echo "FAIL: the run in $parent exited $status: $(tail -n 3 "$fixture/run.log")" >&2
    exit 1
  fi
  [ -s "$APIL21_RECORD" ] || { echo "FAIL: the run in $parent recorded no docker call" >&2; exit 1; }
  tag="$(awk -F '\t' '$1 == "compose" {print $2; exit}' "$APIL21_RECORD")"
  case "$tag" in
    apilite-test:????????????????????????????????-worktree) ;;
    *) echo "FAIL: '$tag' is not apilite-test:<32 characters>-worktree" >&2; exit 1 ;;
  esac
  tags+=("$tag")
done

if [ "${tags[0]}" = "${tags[1]}" ]; then
  echo "FAIL: distinct worktrees share ${tags[0]}" >&2
  exit 1
fi
echo 'PASS apil21-tag-collision: distinct worktrees have distinct tags'
