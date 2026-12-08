#!/usr/bin/env bash
# Provenance: APIL-21, the resolved SDK version in every stage's log.
# `stage.sh sdk <stage>` writes the SDK version and the runtimes the container resolved to the console and to
# <stage>/sdk-info.log; a failing dotnet fails it; it needs a prepared stage like every other command. A function
# stands in for dotnet.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT

mkdir -p "$fixture/repo/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$fixture/repo/docker/test/"
stage_sh="$fixture/repo/docker/test/stage.sh"

dotnet() {
  [ "${APIL21_DOTNET_FAILS:-}" != "$1" ] || return 7
  case "$1" in
    --version) printf '10.0.999\n' ;;
    --list-runtimes) printf 'Microsoft.NETCore.App 10.0.998 [/usr/share/dotnet/shared/Microsoft.NETCore.App]\n' ;;
    *) return 9 ;;
  esac
}
export -f dotnet

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

status=0
bash "$stage_sh" sdk unit > "$fixture/unprepared.log" 2>&1 || status=$?
[ "$status" -eq 2 ] || fail "sdk on an unprepared stage exited $status, not 2"
[ ! -e "$fixture/repo/.dev-temp/test-results/unit/sdk-info.log" ] || fail "sdk wrote a log for an unprepared stage"

bash "$stage_sh" prepare unit > /dev/null 2>&1 || fail "prepare failed"
status=0
bash "$stage_sh" sdk unit > "$fixture/sdk.log" 2>&1 || status=$?
[ "$status" -eq 0 ] || fail "sdk exited $status: $(cat "$fixture/sdk.log")"
log="$fixture/repo/.dev-temp/test-results/unit/sdk-info.log"
for file in "$fixture/sdk.log" "$log"; do
  grep -qx '10.0.999' "$file" || fail "$file does not hold the SDK version line"
  grep -q 'Microsoft.NETCore.App 10.0.998' "$file" || fail "$file does not hold the runtime line"
done

for failing in --version --list-runtimes; do
  status=0
  APIL21_DOTNET_FAILS="$failing" bash "$stage_sh" sdk unit > "$fixture/failing.log" 2>&1 || status=$?
  [ "$status" -ne 0 ] || fail "sdk passed although dotnet $failing failed"
done

status=0
bash "$stage_sh" sdk curl-prod > /dev/null 2>&1 || status=$?
[ "$status" -eq 2 ] || fail "sdk accepted a stage that does not exist (exit $status)"

[ "$failures" -eq 0 ]
echo "PASS apil21-sdk-info: stage.sh sdk reports the SDK and runtimes, logs them and fails with dotnet"
