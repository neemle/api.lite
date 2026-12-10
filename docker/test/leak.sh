#!/usr/bin/env bash
# Stage leak (docs/testing.md "Leak profile"): a profile of the managed heap of the demo under a fixed load, with
# dotnet-counters, run by docker/test/stage.sh inside the test container. The demo is the dev/runtime build the stage
# built
# (demo/bin/Release/net10.0, as the curl suite starts it); the tool is the dotnet-counters package, whose size and
# SHA-512
# are pinned here and verified before it is installed, as docker/test/sbom.sh does for CycloneDX. Nothing is added to a
# shipped assembly or to a package.
#
#   leak.sh verify <file> <sha512-base64> <size>   the file has that size and that SHA-512, or the script refuses
#   leak.sh fetch <dir>                            download the pinned package into <dir>/feed and verify it
#   leak.sh install <dir>                          verify it again and install the tool into <dir>/bin
#   leak.sh profile <dir> <results>                start the demo, drive the load (one warm-up round, then LEAK_PASSES
#                                                  rounds of LEAK_ITERATIONS iterations), read the heap after each, give
#                                                  the verdict of security/leak-verdict.sh
#
# Exit status: 0 no growth beyond the rule, 1 the verdict is FAIL or the load did not do what it says, 2 usage,
# 3 refused (a pin did not match, a file is missing, the demo did not start, the counters could not be read).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
readonly here repo
readonly security="$here/security"

# dotnet-counters 10.0.750501 (Microsoft, MIT): the size and SHA-512 are those of the package on nuget.org.
readonly version="10.0.750501"
readonly pinned_sha512="J11umV/f3cgabxfJYbPIl+60T3UXPblkNYbeJeIfcgXa2g4eWlzeYH/l15nkDIJF83HGNA4YoHaGUJSi9I9ATQ=="
readonly pinned_size=6689943
readonly nupkg="dotnet-counters.$version.nupkg"
readonly source_url="https://api.nuget.org/v3-flatcontainer/dotnet-counters/$version/dotnet-counters.$version.nupkg"
readonly passes="${LEAK_PASSES:-6}"
readonly iterations="${LEAK_ITERATIONS:-100}"
readonly startup_seconds=30
readonly idle_seconds="${LEAK_IDLE_SECONDS:-2}"
readonly sample_seconds=4
export BASE="${LEAK_BASE:-http://127.0.0.1:5088}"

usage() {
  echo "usage: leak.sh <verify <file> <sha512-base64> <size>|fetch <dir>|install <dir>|profile <dir> <results>>" >&2
  exit 2
}

refuse() {
  echo "leak.sh: refused: $*" >&2
  exit 3
}

verify() {
  local file="$1" want_sha512="$2" want_size="$3" size sha512
  [ -f "$file" ] || refuse "no such file: $file"
  size="$(wc -c < "$file" | tr -d ' ')"
  [ "$size" = "$want_size" ] || refuse "size of $nupkg is $size bytes, pinned $want_size"
  sha512="$(openssl dgst -sha512 -binary "$file" | openssl base64 -A)"
  [ "$sha512" = "$want_sha512" ] || refuse "SHA512 of $nupkg is $sha512, pinned $want_sha512"
  echo "leak.sh: $nupkg: size $size and SHA512 match the pins"
}

download=""
drop_download() {
  if [ -n "$download" ]; then rm -f "$download"; fi
}

fetch() {
  local feed="$1/feed"
  mkdir -p "$feed"
  download="$(mktemp "$feed/download.XXXXXX")"
  trap drop_download EXIT
  curl --fail --silent --show-error --location --proto-redir '=https' --retry 3 --max-time 300 --output "$download" \
    "${LEAK_NUPKG_URL:-$source_url}"
  verify "$download" "$pinned_sha512" "$pinned_size"
  mv "$download" "$feed/$nupkg"
}

install() {
  local dir="$1" feed="$1/feed"
  verify "$feed/$nupkg" "$pinned_sha512" "$pinned_size"
  printf '<configuration><packageSources><clear /><add key="verified" value="%s" /></packageSources>' "$feed" \
    > "$dir/nuget.config"
  printf '</configuration>\n' >> "$dir/nuget.config"
  NUGET_PACKAGES="$dir/packages" dotnet tool install dotnet-counters --version "$version" --tool-path "$dir/bin" \
    --configfile "$dir/nuget.config"
}

demo_pid=""
work=""

# stop_demo: TERM, at most 15 checks 0.1 s apart for the process to exit, then KILL, then wait: a demo that ignores TERM
# cannot hang the stage.
stop_demo() {
  local tenths=0
  [ -z "$demo_pid" ] || kill "$demo_pid" 2> /dev/null || true
  while [ -n "$demo_pid" ] && kill -0 "$demo_pid" 2> /dev/null && [ "$tenths" -lt 15 ]; do
    sleep 0.1
    tenths=$((tenths + 1))
  done
  [ -z "$demo_pid" ] || ! kill -0 "$demo_pid" 2> /dev/null || kill -KILL "$demo_pid" 2> /dev/null || true
  [ -z "$demo_pid" ] || wait "$demo_pid" 2> /dev/null || true
  demo_pid=""
}

cleanup() {
  stop_demo
  [ -z "$work" ] || rm -rf "$work"
}

start_demo() {
  local folder="$repo/demo/bin/Release/net10.0"
  [ -f "$folder/ApiLiteDemo.dll" ] || refuse "the demo is not built (no $folder/ApiLiteDemo.dll)"
  if curl -s -o /dev/null --max-time 2 "$BASE/"; then
    refuse "something already answers on $BASE; the profile would measure that, not its own demo"
  fi
  (cd "$folder" && ASPNETCORE_URLS="$BASE" exec dotnet ApiLiteDemo.dll) > "$2/demo-server.log" 2>&1 &
  demo_pid=$!
  SECONDS=0
  while [ "$SECONDS" -lt "$startup_seconds" ]; do
    kill -0 "$demo_pid" 2> /dev/null || { cat "$2/demo-server.log"; refuse "the demo exited before it answered"; }
    [ "$(curl -s -o /dev/null --max-time 2 -w '%{http_code}' "$BASE/openapi.json" || true)" != 200 ] || return 0
    sleep 0.5
  done
  refuse "the demo did not answer 200 on $BASE/openapi.json within $startup_seconds s"
}

# drive_round <label> <results>: one round of the fixed load; any answer that is not the one the round expects fails.
drive_round() {
  LEAK_MISMATCHES=0
  leak_drive "$iterations"
  echo "--- $1: $iterations iterations, $LEAK_REQUESTS requests so far, $LEAK_MISMATCHES unexpected answer(s)"
  [ "$LEAK_MISMATCHES" -eq 0 ] || { echo "leak.sh: FAILED: the load did not get the answers it expects" >&2; exit 1; }
}

# sample <tool> <results> <pass>: the demo is left idle for a moment, then its System.Runtime counters are read for a
# few seconds; what the heap holds after the last collection (the "survivors": generations 1 and 2, the large object
# heap and the pinned object heap) goes into the series, and every size read into leak-memory.tsv.
sample() {
  local csv="$2/counters-pass-$3" sizes survivors
  sleep "$idle_seconds"
  "$1/bin/dotnet-counters" collect --process-id "$demo_pid" --counters System.Runtime --format csv --output "$csv" \
    --refresh-interval 1 --duration "00:00:0$sample_seconds" > /dev/null
  [ -s "$csv.csv" ] || refuse "dotnet-counters wrote no $csv.csv"
  sizes="$(bash "$security/leak-verdict.sh" extract "$csv.csv")" || { head -n 20 "$csv.csv" >&2; exit 3; }
  survivors="$(printf '%s\n' "$sizes" | awk -F '\t' '$1 == "survivors" { print $2 }')"
  printf '%s\t%s\n' "$3" "$survivors" >> "$2/leak-series.tsv"
  printf '%s\t%s\n' "$3" "$(printf '%s\n' "$sizes" | awk -F '\t' '{ printf "%s=%s ", $1, $2 }')" >> "$2/leak-memory.tsv"
}

profile() {
  local tool="$1" results="$2" pass
  [ -x "$tool/bin/dotnet-counters" ] || refuse "no dotnet-counters at $tool/bin (run install first)"
  # shellcheck source=/dev/null
  source "$security/leak-load.sh"
  work="$(mktemp -d)"
  export LEAK_BODY="$work/body"
  trap cleanup EXIT
  : > "$results/leak-series.tsv"
  : > "$results/leak-memory.tsv"
  start_demo "$tool" "$results"
  drive_round "warm-up" "$results"
  for ((pass = 1; pass <= passes; pass++)); do
    drive_round "pass $pass" "$results"
    sample "$tool" "$results" "$pass"
  done
  stop_demo
  cat "$results/leak-memory.tsv"
  bash "$security/leak-verdict.sh" verdict "$results/leak-series.tsv" | tee "$results/leak-verdict.txt"
}

case "${1:-}:$#" in
  verify:4) verify "$2" "$3" "$4" ;;
  fetch:2) fetch "$2" ;;
  install:2) install "$2" ;;
  profile:3) profile "$2" "$3" ;;
  *) usage ;;
esac
