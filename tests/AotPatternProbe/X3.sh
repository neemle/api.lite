#!/usr/bin/env bash
# Section 803 provenance: APIL-151, FULL, round 1.
set -euo pipefail
root=$1
tmp=$(mktemp -d "$2/x3.XXXXXX")
mkdir "$tmp/work"
export old="$tmp/old-image" built="$tmp/build-attempted"
touch "$old"

docker() {
  case "$1" in
    image)
      if [[ $2 == rm ]]; then
        echo "daemon unavailable" >&2
        return 1
      fi
      [[ $2 == inspect && -e $old ]]
      ;;
    build)
      touch "$built"
      echo "publish failed" >&2
      return 1
      ;;
    *) return 1 ;;
  esac
}
export -f docker

if bash "$root/tests/AotPatternProbe/publish.sh" \
    "$tmp/work" apilite-apil151-tl:stale; then
  exit 1
fi
if [[ -e $built && -e $old ]]; then
  echo "FAIL: continued after failed invalidation with stale image"
  exit 1
fi
