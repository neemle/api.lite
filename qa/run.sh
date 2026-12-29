#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA). $1 is the workspace that holds head/ (the tree under test).
set -uo pipefail
work="$1"
base_sha=758e0299b5aac4b1792735a5a27360d763062e9b
unit=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
log() { grep -E 'QAPROBE|error [A-Z]+[0-9]+|^  Failed |^Total tests|Passed!|Failed!' | cut -c 1-300; }

echo "::group::differential"
cp -R "$work/head" "$work/base"
rm -rf "$work/base/src/Neemle.ApiLite.Generator"
git -C "$work/head" fetch -q --depth=1 origin "$base_sha"
git -C "$work/head" archive "$base_sha" src/Neemle.ApiLite.Generator | tar -x -C "$work/base"
git -C "$work/head" diff --stat "$base_sha" HEAD -- src
rm -r "$work/base/tests/Neemle.ApiLite.UnitTests/ArgumentPlans"
for t in head base; do
  echo "QAPROBE tree=$t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaProbe' \
    --logger 'console;verbosity=detailed' 2>&1) | log
done
h="$work/head/.dev-temp/qa-probe"
b="$work/base/.dev-temp/qa-probe"
echo "QAPROBE DIFF head=$(ls "$h" | wc -l) base=$(ls "$b" | wc -l)"
differing="$(diff -rq "$h" "$b" | wc -l)"
echo "QAPROBE DIFF differing-or-one-sided=$differing"
diff -rq "$h" "$b" | head -20
diff -r "$h" "$b" | head -120 | cut -c 1-300
echo "::endgroup::"

generator="$work/head/src/Neemle.ApiLite.Generator"
cp -R "$generator" "$work/pristine"
restore() { cp "$work"/pristine/*.cs "$generator/"; }

# Control of the differential: a mutated generator must give records that are not base records.
python3 -I "$work/head/qa/mutate.py" "$work/head" q3-param-entry-required-flipped
rm -rf "$h"
(cd "$work/head" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaProbe' 2>&1) | log | tail -3
echo "QAPROBE CONTROL differing-under-mutant=$(diff -rq "$h" "$b" | wc -l)"
restore

rm "$work/head/tests/Neemle.ApiLite.UnitTests/QaProbeTests.cs"
filter="FullyQualifiedName~ArgumentPlan|FullyQualifiedName~Mcp|FullyQualifiedName~BodyGraph"
filter="$filter|FullyQualifiedName~PlannedShape|FullyQualifiedName~Oblivious|FullyQualifiedName~ParameterRoles"
filter="$filter|FullyQualifiedName~EmptyAlias|FullyQualifiedName~RefusalOrder"
filter="$filter|FullyQualifiedName~ShadowedGuid|FullyQualifiedName~RequiredOverride"
filter="$filter|FullyQualifiedName~OperationBoundary|FullyQualifiedName~PlanConsumption"

for name in $(python3 -I "$work/head/qa/mutate.py" "$work/head" list); do
  python3 -I "$work/head/qa/mutate.py" "$work/head" "$name" || { echo "VERDICT $name NOT-APPLIED"; continue; }
  out="$work/$name.log"
  (cd "$work/head" && dotnet test "$unit" -c Release --logger 'console;verbosity=normal' --filter "$filter") >"$out" 2>&1
  status=$?
  grep -E '^  Failed |error [A-Z]+[0-9]+' "$out" | head -6 | cut -c 1-260
  if ! grep -q '^Total tests' "$out"; then
    echo "VERDICT $name NO-TESTS-RUN"
    tail -20 "$out"
  elif [ "$status" -ne 0 ]; then
    echo "VERDICT $name RED failed=$(grep -cE '^  Failed ' "$out") $(grep -E '^Total tests' "$out")"
  else
    echo "VERDICT $name GREEN-filtered $(grep -E '^Total tests' "$out")"
    (cd "$work/head" && dotnet test "$unit" -c Release --logger 'console;verbosity=normal') >"$out" 2>&1
    full=$?
    grep -E '^  Failed ' "$out" | head -6 | cut -c 1-260
    echo "VERDICT $name full-suite exit=$full failed=$(grep -cE '^  Failed ' "$out") $(grep -E '^Total tests' "$out")"
  fi
  restore
done
