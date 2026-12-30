#!/usr/bin/env bash
# THROWAWAY (APIL-221): one mutant (or the control) against the plan, graph, golden, refusal and MCP tests. $1 the
# tree, $2 the mutant or "control". Exit 0 when the result is the expected one: the control green, a mutant red by
# failing tests (not by a build error).
set -uo pipefail
tree="$1"
name="$2"
filter="FullyQualifiedName~ArgumentPlan|FullyQualifiedName~Mcp|FullyQualifiedName~BodyGraph"
filter="$filter|FullyQualifiedName~PlannedShape|FullyQualifiedName~Oblivious|FullyQualifiedName~ParameterRoles"
filter="$filter|FullyQualifiedName~EmptyAlias|FullyQualifiedName~RefusalOrder"
filter="$filter|FullyQualifiedName~ShadowedGuid|FullyQualifiedName~RequiredOverride"
filter="$filter|FullyQualifiedName~OperationBoundary|FullyQualifiedName~PlanConsumption"
filter="$filter|FullyQualifiedName~ApiParam|FullyQualifiedName~Validation"
filter="$filter|FullyQualifiedName~UnreadArgument"

rm -f "$tree/tests/Neemle.ApiLite.UnitTests/QaCorpusTests.cs"
if [ "$name" != control ]; then python3 -I kit/qa/mutate.py "$tree" "$name" || exit 2; fi
git -C "$tree" diff --stat -- src

log="$(mktemp)"
bash kit/qa/test.sh "$tree" "dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release \
  --logger 'console;verbosity=normal' --filter '$filter'" > "$log" 2>&1
status=$?
grep -E '^  Failed |error [A-Z]+[0-9]+|^Total tests|^ +Passed: |^ +Failed: ' "$log" | sed 's/^/    /' | cut -c 1-260
if ! grep -q '^Total tests' "$log"; then tail -30 "$log"; echo "VERDICT $name NO-TESTS-RUN (build error?)"; exit 1; fi
if [ "$status" -eq 0 ]; then result=GREEN; else result=RED; fi
echo "VERDICT $name $result failed=$(grep -cE '^  Failed ' "$log") $(grep -E '^Total tests' "$log")"
if [ "$name" = control ]; then [ "$result" = GREEN ]; else [ "$result" = RED ]; fi
