#!/usr/bin/env bash
# APIL-228: the publish step of docker/demo/Dockerfile prints no warning. Reads the log of a build that ran that step
# (docker build --progress=plain --no-cache-filter build) and fails at any output line of the step that says "warning",
# whoever printed it: MSBuild, the C# or AOT compiler, cmake, clang or the linker. TreatWarningsAsErrors does not fail
# the publish at a warning of the native compile, so the image builds green with it. The NuGet audit warnings (NU1901 to
# NU1904) pass, as the publish line exempts them. A log with no publish step, or with one that did not run, fails too.
# CI runs it from run.sh beside it (job 6 curl-prod); tests/shell/apil228-publish-warnings.sh tests it.
# usage: tests/AotValidationProbe/warnings.sh <build log>
set -euo pipefail

if [ "$#" -ne 1 ] || [ ! -f "$1" ]; then
  echo "usage: warnings.sh <log of docker build --progress=plain>" >&2
  exit 2
fi
readonly log="$1"

step="$(sed -n 's/^#\([0-9][0-9]*\) \[build [0-9/]*\] RUN .*dotnet publish .*/\1/p' "$log" | sort -u)"
[[ $step =~ ^[0-9]+$ ]] || { echo "warnings.sh: the log does not have exactly one publish step: '$step'" >&2; exit 1; }
# The output of the step: its lines that carry the seconds since it started. Its header, which quotes the command and
# so names TreatWarningsAsErrors, is not output.
output="$(grep -E "^#$step [0-9]+\.[0-9]+ " "$log" || true)"
grep -qF 'ApiLiteDemo -> /out/' <<<"$output" ||
  { echo "warnings.sh: step $step shows no publish of the demo (cached, or it failed)" >&2; exit 1; }
# Exempt only as the diagnostic's own code ("<origin> : warning NU1903: ..."), never as text another warning quotes.
found="$(grep -i 'warning' <<<"$output" |
  grep -vE '^#[0-9]+ [0-9.]+ +([^:]+ : warning NU190[1-4]: |0 Warning\(s\)$)' || true)"
if [ -n "$found" ]; then
  echo "warnings.sh: the publish printed $(grep -c . <<<"$found") line(s) with a warning:" >&2
  printf '%s\n' "$found" >&2
  exit 1
fi
echo "warnings.sh: the publish (step $step) printed no warning"
