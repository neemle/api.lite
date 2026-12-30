#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA). $1 is the workspace that holds head/ (the tree under test) and base/ (758e0299).
set -uo pipefail
work="$1"
u=tests/Neemle.ApiLite.UnitTests
unit=$u/Neemle.ApiLite.UnitTests.csproj
cp "$work/head/$u/QaMergedTests.cs" "$work/base/$u/"
for t in head base; do
  echo "QATREE $t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaMergedTests' \
    --logger 'console;verbosity=detailed' 2>&1) \
    | grep -E 'QAMERGED|error [A-Z]+[0-9]+|^  Failed |^Total tests|^ +(Passed|Failed):' | cut -c 1-420 | sed "s/^/$t /"
done
