#!/usr/bin/env bash
# THROWAWAY (APIL-40 option G probe).
set -uo pipefail
cd "$(dirname "$0")/.."
root="$PWD"; out="$(mktemp -d)"
export DOTNET_CLI_UI_LANGUAGE=en
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 2>&1 | grep -E ' error |Successfully created' | sort -u | head -20

# label, project, extra args; keeps the project's obj when FRESH=0
build() {
  local label="${1:?}" project="${2:?}"; shift 2
  local dir; dir="$(dirname "$project")"
  [ "${FRESH:-1}" = 1 ] && rm -rf "${dir:?}/bin" "${dir:?}/obj"
  local log="${out:?}/$label.log" start end
  start=$(date +%s.%N)
  dotnet build "$project" -c Release -nodeReuse:false -p:UseSharedCompilation=false -v:n "$@" > "$log" 2>&1
  local code=$?
  end=$(date +%s.%N)
  echo "CASE $label exit=$code seconds=$(echo "$end - $start" | bc)"
  grep -oE '(warning|error) (APILITE[0-9]+|CS[0-9]+|PRECOMPILE[0-9]+|MSB[0-9]+)[^\[]*' "$log" | sed -E 's#'"$root"'/##g' | grep -vE 'warning CS(8618|1591|8602|8604|8601|8603)' | sort -u | cut -c 1-330 | head -12 | sed "s/^/$label /"
  grep -oE 'ApiLiteRunner : (PEERS|GENERATE|warning|error)[^\[]*' "$log" | sort -u | cut -c 1-420 | sed "s/^/$label /"
  rm -rf "${out:?}/${label:?}.gen"
  cp -r "$dir/obj/Release/net10.0/generated/Neemle.ApiLite.Generator" "$out/$label.gen" 2>/dev/null || mkdir -p "$out/$label.gen"
}
same() { # title a b
  if diff -r "$out/$2.gen" "$out/$3.gen" > "$out/diff.txt" 2>&1; then echo "SAME $1 ($(find "$out/$2.gen" -type f | wc -l) files)"
  else echo "DIFF $1"; grep -E '^(<|>|Only|diff)' "$out/diff.txt" | cut -c 1-200 | head -6 | sed "s|^|DIFF $1 ::|"; fi
}

P=-p:ApiLitePreCompile=true
OFF=-p:ApiLitePreCompileReadPeers=false
H=qa40/host/Host.csproj
for c in P1 P2 P3 P4 P5 P6 ADD OPT REACT; do
  build "$c-twin" $H -p:Case=$c -p:Twin=true $P
  build "$c-read" $H -p:Case=$c $P
  build "$c-off" $H -p:Case=$c $P $OFF
  same "$c read=twin" "$c-read" "$c-twin"
  same "$c off=twin(should-differ)" "$c-off" "$c-twin"
done
build OSC-read $H -p:Case=OSC $P
build UNUSED-off $H -p:Case=UNUSED $P $OFF
build UNUSED-read $H -p:Case=UNUSED $P
same "UNUSED read=off" UNUSED-read UNUSED-off
build P3-incompiler $H -p:Case=P3

# correct hosts: reading peers must change nothing
for pair in "DEMO demo/ApiLiteDemo.csproj" "PHONE demo-phone/PhoneDemo.csproj" "FW qa40/fw/Fw.csproj"; do
  set -- $pair
  build "$1-off" "$2" $P $OFF
  build "$1-read" "$2" $P
  same "$1 read=off" "$1-read" "$1-off"
done
build FW-incompiler qa40/fw/Fw.csproj

# incremental build and a changed peer input
gen=qa40/host/obj/Release/net10.0/generated/Neemle.ApiLite.Generator
stamp() { (cd "${gen:?}" && find . -type f -exec stat -c '%n %Y' {} \; | sort); }
build INC-1 $H -p:Case=OPT $P
stamp > "$out/s1"; sleep 2
FRESH=0 build INC-2 $H -p:Case=OPT $P
stamp > "$out/s2"
cmp -s "$out/s1" "$out/s2" && echo "INC unchanged: files untouched" || { echo "INC files rewritten"; diff "$out/s1" "$out/s2" | head -4; }
printf '30\n' >| qa40/host/limits.txt
FRESH=0 build INC-3 $H -p:Case=OPT $P
same "INC changed-input differs from first" INC-3 INC-1
grep -rhE '39' "$out/INC-3.gen" | head -2 | cut -c 1-160 | sed "s/^/INC-3 /"
printf '3\n' >| qa40/host/limits.txt
build DET-a $H -p:Case=OPT $P
build DET-b $H -p:Case=OPT $P
same "determinism" DET-a DET-b

bash qa40/big.sh qa40/host/Big.cs
for n in 1 2 3; do
  build "BIG-off$n" $H -p:Case=BASE -p:Twin=true $P $OFF
  build "BIG-read$n" $H -p:Case=BASE -p:Twin=true $P
done
