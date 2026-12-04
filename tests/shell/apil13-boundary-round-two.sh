#!/usr/bin/env bash
# Provenance: APIL-13 FULL round 2, T1.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

# Docker provides deterministic scheduling points. No daemon is used.
# All filesystem effects, including "outside", remain inside fixture.
docker() {
  if [ "$1" = info ]; then
    if [ "$APIL13_RACE_CASE" = ancestor ]; then
      mv "$APIL13_RACE_REPO/.dev-temp" \
        "$APIL13_RACE_REPO/.dev-temp-before-swap"
      ln -s "$APIL13_RACE_OUTSIDE" "$APIL13_RACE_REPO/.dev-temp"
    fi
    printf '["name=seccomp,profile=builtin"]\n'
  elif [ "$1" = run ] && [ "$APIL13_RACE_CASE" = stage ]; then
    case " $* " in
      *" /src/tests/shell/apil13-result-boundary.sh "*)
        mv "$APIL13_RACE_REPO/.dev-temp/test-results/unit" \
          "$APIL13_RACE_REPO/.dev-temp/test-results/unit-before-swap"
        ln -s "$APIL13_RACE_OUTSIDE" \
          "$APIL13_RACE_REPO/.dev-temp/test-results/unit"
        ;;
    esac
  fi
  return 0
}
export -f docker

failures=0
for mode in ancestor stage; do
  case_dir="$fixture/$mode"
  export APIL13_RACE_CASE="$mode"
  export APIL13_RACE_REPO="$case_dir/repo"
  export APIL13_RACE_OUTSIDE="$case_dir/outside"

  mkdir -p "$APIL13_RACE_REPO/docker/test"
  mkdir -p "$APIL13_RACE_REPO/.dev-temp/test-results/unit"
  mkdir -p "$APIL13_RACE_OUTSIDE/test-results/unit"
  cp "$repo/docker/test/run.sh" "$APIL13_RACE_REPO/docker/test/run.sh"
  cp "$repo/docker/test/output-dirs.sh" "$APIL13_RACE_REPO/docker/test/output-dirs.sh"
  printf 'keep\n' > "$APIL13_RACE_OUTSIDE/test-results/unit/sentinel"

  status=0
  bash "$APIL13_RACE_REPO/docker/test/run.sh" unit \
    > "$case_dir/run.log" 2>&1 || status=$?

  # run.sh ran to the end of its stage past the swap, so a script that died on something else cannot pass.
  if ! grep -qF '=== stage unit: PASS' "$case_dir/run.log"; then
    echo "FAIL: $mode: run.sh did not reach the end of the stage; exit=$status," \
      "log: $(tail -n 3 "$case_dir/run.log")" >&2
    failures=$((failures + 1))
  fi
  if [ "$mode" = ancestor ]; then
    if [ ! -L "$APIL13_RACE_REPO/.dev-temp" ]; then
      echo "FAIL: ancestor schedule was not reached." >&2
      failures=$((failures + 1))
    elif [ ! -f "$APIL13_RACE_OUTSIDE/test-results/unit/sentinel" ]; then
      echo "FAIL: ancestor swap deleted outside data; exit=$status." >&2
      failures=$((failures + 1))
    fi
  else
    if [ ! -L "$APIL13_RACE_REPO/.dev-temp/test-results/unit" ]; then
      echo "FAIL: stage schedule was not reached." >&2
      failures=$((failures + 1))
    elif [ -e "$APIL13_RACE_OUTSIDE/shell-apil13-root-refusal.log" ]; then
      echo "FAIL: stage swap redirected a host log outside; exit=$status." >&2
      failures=$((failures + 1))
    fi
  fi
done

[ "$failures" -eq 0 ]
echo "PASS apil13-boundary-round-two: run.sh deleted and wrote nothing outside after the swap"
