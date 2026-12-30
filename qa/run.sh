#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA delta). $1 is the workspace that holds head/ (the tree under test) and base/ (758e0299).
set -uo pipefail
work="$1"
unit=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
cp "$work/head/tests/Neemle.ApiLite.UnitTests/QaTwinTests.cs" "$work/head/tests/Neemle.ApiLite.UnitTests/QaRunTests.cs" \
  "$work/base/tests/Neemle.ApiLite.UnitTests/"
for t in head base; do
  filter='FullyQualifiedName~QaTwin|FullyQualifiedName~QaRunTests'
  echo "QATREE $t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter "$filter" --logger 'console;verbosity=detailed' 2>&1) \
    | grep -E 'QATWIN|QARUN|QAPEER|Error Message|error CS[0-9]+|^  Failed |^Total tests|Passed!|Failed!' | cut -c 1-330 \
    | sed "s/^/$t /"
done
