#!/usr/bin/env bash
# Provenance (section 3.3): APIL-227, section 803 FULL pass, round 1, finding F3 (Speed). The source below this
# header is the reviewer's, unchanged.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
probe="$repo/tests/AotOpenSslProbe/run.sh"

source <(sed -n '/^expect() {$/,/^}$/p' "$probe")
declare -F expect >/dev/null

server=healthy
answer='{"events":[]}'
delays=0

docker() {
  [[ "$1" == inspect ]] || return 2
  printf '%s\n' 'running exit=0'
}

sleep() {
  delays=$((delays + 1))
}

pass() { :; }

fail() {
  echo "Unexpected assertion failure: $*" >&2
  exit 2
}

for iteration in {1..12}; do
  expect "healthy request $iteration" '"events":[]'
done

if (( delays != 0 )); then
  echo "FAIL: $delays unconditional sleeps on healthy responses"
  exit 1
fi

echo "PASS: healthy responses require no sleep"
