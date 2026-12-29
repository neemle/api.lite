#!/usr/bin/env bash
# THROWAWAY (APIL-219): one mutant (or the control) against the gate tests. $1 the tree, $2 the mutant or "control".
# Exit 0 when the result is the expected one: the control green, a mutant red by failing tests (not by a build error).
set -uo pipefail
tree="$1"
name="$2"
filter="FullyQualifiedName~HostMemberNames|FullyQualifiedName~GateQuestions|FullyQualifiedName~Golden"
filter="$filter|FullyQualifiedName~ModelMcp|FullyQualifiedName~PermissionDenial|FullyQualifiedName~McpRoleGate"
filter="$filter|FullyQualifiedName~McpAuthorization|FullyQualifiedName~McpTenant|FullyQualifiedName~McpEmptyRoot"

git -C "$tree" show HEAD:src/Neemle.ApiLite.Generator/McpToolGenerator.cs > "$tree/src/Neemle.ApiLite.Generator/McpToolGenerator.cs"
git -C "$tree" show HEAD:src/Neemle.ApiLite.Generator/McpToolGenerator.Access.cs > "$tree/src/Neemle.ApiLite.Generator/McpToolGenerator.Access.cs"
git -C "$tree" show HEAD:src/Neemle.ApiLite.Generator/McpToolGenerator.Permission.cs > "$tree/src/Neemle.ApiLite.Generator/McpToolGenerator.Permission.cs"
if [ "$name" != control ]; then python3 -I kit/qa/mutate.py "$tree" "$name" || exit 2; fi
git -C "$tree" diff --stat

log="$(mktemp)"
bash kit/qa/test.sh "$tree" "dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release \
  --logger 'console;verbosity=normal' --filter '$filter'" > "$log" 2>&1
status=$?
grep -E '^  Failed |error [A-Z]+[0-9]+|^Total tests|^ +Passed: |^ +Failed: ' "$log" | sed 's/^/    /' | cut -c 1-260
if grep -qE 'error (CS|MSB)[0-9]+' "$log"; then echo "VERDICT $name BROKEN (build error)"; exit 1; fi
if ! grep -q '^Total tests' "$log"; then tail -30 "$log"; echo "VERDICT $name NO-TESTS-RUN"; exit 1; fi
if [ "$status" -eq 0 ]; then result=GREEN; else result=RED; fi
echo "VERDICT $name $result failed=$(grep -cE '^  Failed ' "$log")"
if [ "$name" = control ]; then [ "$result" = GREEN ]; else [ "$result" = RED ]; fi
