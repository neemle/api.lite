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
  grep -oE '(warning|error) (APIPROBE|APILITE[0-9]+|CS[0-9]+|AD0001|PRECOMPILE[0-9]+)[^\[]*(\[[^/].*)?' "$log" \
    | sed -E 's# \[/.*##' | sort -u | cut -c 1-900 | sed "s/^/$label /"
  grep -E 'Total (generator|analyzer) execution time|^ +[<0-9.]+ +<?[0-9]+ +Neemle\.ApiLite\.Generator\.[A-Za-z]+' "$log" | sort -u | head -20 | sed "s/^/$label /"
}

bash qa40/big.sh qa40/host/Big.cs
for n in 1 2 3; do
  build "BIG$n" qa40/host/Host.csproj -p:Case=BASE -p:Twin=true -p:ReportAnalyzer=true -v:n
done
build BIG-OFF qa40/host/Host.csproj -p:Case=BASE -p:Twin=true -p:ReportAnalyzer=true -p:NoWarn=APIPROBE -v:n
