#!/usr/bin/env bash
# THROWAWAY (APIL-40 design probe).
set -uo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_UI_LANGUAGE=en
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 2>&1 | grep -E 'error|Successfully created' | sort -u | head -20

build() { # label, project, extra args
  local label="$1" project="$2"; shift 2
  rm -rf "$(dirname "$project")/bin" "$(dirname "$project")/obj"
  local log; log="$(mktemp)"
  dotnet build "$project" -c Release -nodeReuse:false -p:UseSharedCompilation=false "$@" > "$log" 2>&1
  local code=$?
  echo "CASE $label exit=$code"
  grep -oE '(warning|error) (DUMP|APIPROBE|APILITE[0-9]+|CS[0-9]+|AD0001|PRECOMPILE[0-9]+)[^\[]*(\[[^/].*)?' "$log" \
    | sed -E 's# \[/.*##' | sort -u | cut -c 1-900 | sed "s/^/$label /"
  grep -E 'Total (generator|analyzer) execution time|^ +[<0-9.]+ +<?[0-9]+ +Neemle\.ApiLite\.Generator\.[A-Za-z]+' "$log" | sort -u | head -20 | sed "s/^/$label /"
}

for c in BASE P1 P2 P3 P4 P5 P6 P7 UNUSED; do
  build "$c-dump" qa40/host/Host.csproj -p:Case=$c
done
build P7-twin qa40/host/Host.csproj -p:Case=P7 -p:Twin=true
