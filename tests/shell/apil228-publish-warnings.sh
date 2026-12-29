#!/usr/bin/env bash
# APIL-228: tests/AotValidationProbe/warnings.sh, the gate on the warnings of the demo's publish, against canned build
# logs. The first refused log holds the lines main printed (CI run 52521096962, job 6 curl-prod), paths shortened.
# usage: apil228-publish-warnings.sh
set -uo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
gate="$repo/tests/AotValidationProbe/warnings.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0
checks=0

header='#10 [build 5/6] RUN dotnet pack x.csproj -m:1 && dotnet publish demo/ApiLiteDemo.csproj -p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors=NU1901 -o /out'
published='#10 67.93   ApiLiteDemo -> /out/'

# log <line...>: a build log of a publish step with these output lines between its header and the published line.
log() {
  printf '%s\n' '#9 [build 4/6] COPY . .' '#9 DONE 0.1s' "$header" '#10 25.51   -- Generating done (0.0s)' "$@" \
    "$published" '#10 DONE 68.1s' > "$work/log"
}

# accepted <label> / refused <label> <text the gate prints>: what the gate says of $work/log.
accepted() {
  local out status=0
  out="$(bash "$gate" "$work/log" 2>&1)" || status=$?
  checks=$((checks + 1))
  [ "$status" -eq 0 ] || { echo "FAIL: $1: refused: $out" >&2; failures=$((failures + 1)); }
}
refused() {
  local out status=0
  out="$(bash "$gate" "$work/log" 2>&1)" || status=$?
  checks=$((checks + 1))
  if [ "$status" -ne 1 ] || ! grep -qF -- "$2" <<<"$out"; then
    echo "FAIL: $1: exit $status, not refused for '$2': $out" >&2
    failures=$((failures + 1))
  fi
}

log
accepted 'a publish with no warning'
log '#10 25.51 EXEC : CMake warning :  [/src/demo/ApiLiteDemo.csproj]' \
  '#10 28.57 /src/x/pal_ssl.c(1020,5): warning G1C2C3D7A: expression result unused [-Wunused-value] [/src/demo/ApiLiteDemo.csproj]' \
  '#10 28.57 /src/x/pal_ssl.c(1021,5): warning G1C2C3D7A: expression result unused [-Wunused-value] [/src/demo/ApiLiteDemo.csproj]'
refused 'the three warnings of main' 'printed 3 line(s)'
log '#10 25.51 EXEC : CMake warning :  [/src/demo/ApiLiteDemo.csproj]'
refused 'a warning of the cmake configure alone' 'CMake warning'
log '#10 25.00 CMake Deprecation Warning at CMakeLists.txt:2 (cmake_minimum_required):'
refused 'a warning cmake prints in a form MSBuild does not read' 'Deprecation Warning'
log '#10 60.00 /usr/bin/ld: warning: creating DT_TEXTREL in a PIE'
refused 'a linker warning' 'DT_TEXTREL'
log '#10 23.00 /src/demo/Program.cs(1,1): warning IL2057: x [/src/demo/ApiLiteDemo.csproj]'
refused 'a trim warning' 'IL2057'
log '#10 16.00 /src/demo/ApiLiteDemo.csproj : warning NU1903: Package x has a known high severity vulnerability'
accepted 'a NuGet audit warning'
log '#10 68.00     0 Warning(s)'
accepted 'the summary line of a build with no warning'
log
printf '%s\n' '#8 [build 3/6] RUN apk add --no-cache clang' '#8 1.20 WARNING: opening from cache' >> "$work/log"
accepted 'a warning of another step'
printf '%s\n' "$header" '#10 CACHED' > "$work/log"
refused 'a cached publish step' 'shows no publish of the demo'
printf '%s\n' "$header" '#10 23.00   ApiLiteDemo -> /src/demo/bin/Release/ApiLiteDemo.dll' '#10 ERROR: x' > "$work/log"
refused 'a publish step that did not reach the published folder' 'shows no publish of the demo'
printf '%s\n' '#9 [build 4/6] COPY . .' "#9 1.00 $published" > "$work/log"
refused 'a log with no publish step' 'exactly one publish step'

[ "$failures" -eq 0 ] || exit 1
echo "PASS apil228-publish-warnings: $checks logs, the publish warning gate answers each as expected"
