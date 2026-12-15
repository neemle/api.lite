#!/usr/bin/env bash
# Section 803 provenance: APIL-151, FULL, round 1.
[ "${BASH_VERSINFO[0]}" -ge 5 ] && bash -c '[ "${BASH_VERSINFO[0]}" -ge 5 ]' ||
  { echo "X5.sh: needs bash 5 or newer (Linux); older bash gives a false pass" >&2; exit 2; }
set -euo pipefail
root=$1
tmp=$(mktemp -d "$2/x5.XXXXXX")
repo="$tmp/repo"
mkdir -p "$repo/tests" "$repo/demo" "$repo/src/sample" "$tmp/work"
cp -R "$root/tests/AotPatternProbe" "$repo/tests/"
cp "$root"/{Directory.Build.props,global.json,nuget.config,README.md,LICENSE,.dockerignore} "$repo/"
cp "$root"/demo/Directory.Build.{props,targets} "$repo/demo/"

for d in bin obj .dev-data .dev-temp; do
  mkdir -p "$repo/src/sample/$d"
  dd if=/dev/zero of="$repo/src/sample/$d/payload" \
    bs=1048576 count=1 2>/dev/null
done

docker() {
  case "$1" in
    image) return 0 ;;
    build) return 1 ;;
    *) return 1 ;;
  esac
}
export -f docker

bash "$repo/tests/AotPatternProbe/publish.sh" \
  "$tmp/work" apilite-apil151-tl:size || true
[[ -f "$tmp/work/context/demo/ApiLiteDemo.csproj" ]]
if find "$tmp/work/context/src" -name payload -print | grep -q .; then
  echo "FAIL: ignored payloads retained in staged context"
  exit 1
fi
