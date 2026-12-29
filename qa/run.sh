#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA). $1 is the workspace that holds head/ (the tree under test).
set -uo pipefail
work="$1"
base_sha=758e0299b5aac4b1792735a5a27360d763062e9b
unit=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
log() { grep -E 'QAPROBE|QAPEER|Error Message|Assert\.|error [A-Z]+[0-9]+|^  Failed |^Total tests|Passed!|Failed!' | cut -c 1-300; }

echo "::group::differential"
cp -R "$work/head" "$work/base"
rm -rf "$work/base/src/Neemle.ApiLite.Generator"
git -C "$work/head" fetch -q --depth=1 origin "$base_sha"
git -C "$work/head" archive "$base_sha" src/Neemle.ApiLite.Generator | tar -x -C "$work/base"
git -C "$work/head" diff --stat "$base_sha" HEAD -- src
rm -r "$work/base/tests/Neemle.ApiLite.UnitTests/ArgumentPlans"
for t in head base; do
  echo "QAPROBE tree=$t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaProbe|FullyQualifiedName~QaPeerProof' \
    --logger 'console;verbosity=detailed' 2>&1) | log
done
h="$work/head/.dev-temp/qa-probe"
b="$work/base/.dev-temp/qa-probe"
echo "QAPROBE DIFF head=$(ls "$h" | wc -l) base=$(ls "$b" | wc -l)"
differing="$(diff -rq "$h" "$b" | wc -l)"
echo "QAPROBE DIFF differing-or-one-sided=$differing"
diff -rq "$h" "$b" | head -20
diff -r "$h" "$b" | grep -E '^(diff|[<>] (EXCEPTION|DIAG|COMPILE|==|-- ))' | head -80 | cut -c 1-300
echo "::endgroup::"

# Control of the filtered suite on this runner, no mutant: which of its tests fail here of themselves.
rm "$work/head/tests/Neemle.ApiLite.UnitTests/QaProbeTests.cs" "$work/head/tests/Neemle.ApiLite.UnitTests/QaPeerProofTests.cs"
filter="FullyQualifiedName~ArgumentPlan|FullyQualifiedName~Mcp|FullyQualifiedName~BodyGraph"
filter="$filter|FullyQualifiedName~PlannedShape|FullyQualifiedName~Oblivious|FullyQualifiedName~ParameterRoles"
filter="$filter|FullyQualifiedName~EmptyAlias|FullyQualifiedName~RefusalOrder"
filter="$filter|FullyQualifiedName~ShadowedGuid|FullyQualifiedName~RequiredOverride"
filter="$filter|FullyQualifiedName~OperationBoundary|FullyQualifiedName~PlanConsumption"

out="$work/control.log"
(cd "$work/head" && dotnet test "$unit" -c Release --logger 'console;verbosity=normal' --filter "$filter") >"$out" 2>&1
echo "VERDICT control exit=$? failed=$(grep -cE '^  Failed ' "$out") $(grep -E '^Total tests' "$out")"
grep -E '^  Failed ' "$out" | cut -c 1-200
