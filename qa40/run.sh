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
  grep -oE 'ApiLiteRunner : (PEERS|PHASES|GENERATE|warning|error)[^\[]*' "$log" | sort -u | cut -c 1-420 | sed "s/^/$label /"
  rm -rf "${out:?}/${label:?}.gen"
  cp -r "$dir/obj/Release/net10.0/generated/Neemle.ApiLite.Generator" "$out/$label.gen" 2>/dev/null || mkdir -p "$out/$label.gen"
}
same() { # title a b
  if diff -r "$out/$2.gen" "$out/$3.gen" > "$out/diff.txt" 2>&1; then echo "SAME $1 ($(find "$out/$2.gen" -type f | wc -l) files)"
  else echo "DIFF $1"; grep -E '^(<|>|Only|diff)' "$out/diff.txt" | cut -c 1-200 | head -6 | sed "s|^|DIFF $1 ::|"; fi
}

P=-p:ApiLitePreCompile=true
H=qa40/host/Host.csproj
build OPT-twin $H -p:Case=OPT -p:Twin=true $P
build OPT-read $H -p:Case=OPT $P
same "OPT read=twin" OPT-read OPT-twin
grep -c . qa40/host/obj/Release/net10.0/apilite-precompile/peers.txt
grep -E 'GeneratedMSBuildEditorConfig' qa40/host/obj/Release/net10.0/apilite-precompile/peers.txt | sed -E 's#=.*/#= .../#' | head -2
