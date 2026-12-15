#!/usr/bin/env bash
# Section 803 provenance: APIL-151, FULL, round 1.
set -euo pipefail
root=$1
tmp=$(mktemp -d "$2/x2.XXXXXX")
export marker="$tmp/removed"

docker() {
  case "$1" in
    run)
      echo "Conflict: container name already in use" >&2
      return 125
      ;;
    rm)
      touch "$marker"
      return 0
      ;;
    *) return 1 ;;
  esac
}
export -f docker

if bash "$root/tests/AotPatternProbe/smoke.sh" \
    apilite-apil151-tl:collision; then
  exit 1
fi
if [[ -e $marker ]]; then
  echo "FAIL: cleanup removed a container it did not create"
  exit 1
fi
