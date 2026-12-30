#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA). $1 is the workspace that holds head/ (the tree under test) and base/ (758e0299).
set -uo pipefail
work="$1"
u=tests/Neemle.ApiLite.UnitTests
unit=$u/Neemle.ApiLite.UnitTests.csproj
cp "$work/head/$u/QaEdgeTests.cs" "$work/head/$u/QaPeerProofTests.cs" "$work/base/$u/"
for t in head base; do
  echo "QATREE $t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaEdge|FullyQualifiedName~QaPeerProof' \
    --logger 'console;verbosity=detailed' 2>&1) \
    | grep -E 'QAEDGE|QAPEER|^  Failed |^Total tests' | cut -c 1-260 | sed "s/^/$t /"
done
h="$work/head/.dev-temp/qa-edge"
b="$work/base/.dev-temp/qa-edge"
echo "QAEDGE DIFF head=$(ls "$h" | wc -l) base=$(ls "$b" | wc -l) differing=$(diff -rq "$h" "$b" | wc -l)"
diff -r "$h" "$b" | head -60 | cut -c 1-260
