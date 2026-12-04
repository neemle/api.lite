#!/usr/bin/env bash
# Provenance: APIL-13 FULL round 1, T2.
set -euo pipefail

if [ "$EUID" -ne 0 ]; then
  echo "Run this test as container UID 0." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
failures=0

for script in run.sh stage.sh; do
  set +e
  output="$(bash -c '
    id() { printf "1000\n"; }
    rm() { :; }
    mkdir() { :; }
    cd() { :; }
    docker() { printf "UNEXPECTED_DOCKER\n"; }
    dotnet() { printf "UNEXPECTED_DOTNET\n"; }
    tee() { cat; }
    source "$1" unit
  ' _ "$repo/docker/test/$script" 2>&1)"
  status=$?
  set -e

  if [ "$status" -ne 2 ]; then
    printf 'FAIL: %s accepted actual root; exit=%s\n%s\n' \
      "$script" "$status" "$output" >&2
    failures=$((failures + 1))
  fi
done

[ "$failures" -eq 0 ]
echo "PASS apil13-root-refusal: run.sh and stage.sh refused root with exit 2"
