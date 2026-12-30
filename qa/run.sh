#!/usr/bin/env bash
# THROWAWAY (APIL-221 QA). $1 is the workspace that holds head/ (the tree under test) and base/ (758e0299).
set -uo pipefail
work="$1"
u=tests/Neemle.ApiLite.UnitTests
unit=$u/Neemle.ApiLite.UnitTests.csproj
cp "$work/head/$u/QaEdgeTests.cs" "$work/head/$u/QaProbeTests.cs" "$work/base/$u/"
for t in head base; do
  echo "QATREE $t"
  (cd "$work/$t" && dotnet test "$unit" -c Release --filter 'FullyQualifiedName~QaEdge|FullyQualifiedName~QaProbeTests' \
    --logger 'console;verbosity=detailed' 2>&1) \
    | grep -E 'QAEDGE|QAPROBE (mode|total)|^  Failed |^Total tests|^ +(Passed|Failed):' | cut -c 1-260 | sed "s/^/$t /"
done
for set in qa-edge qa-probe; do
  h="$work/head/.dev-temp/$set"
  b="$work/base/.dev-temp/$set"
  echo "QADIFF $set head=$(ls "$h" | wc -l) base=$(ls "$b" | wc -l) differing=$(diff -rq "$h" "$b" | wc -l)"
  for f in "$h"/*.txt; do
    n=${f##*/}
    cmp -s "$f" "$b/$n" && continue
    # what each side says, stack frames aside
    said() { grep -E '^(EXCEPTION|DIAG|COMPILE) ' "$1" | grep -vE '^DIAG .*CS8785' | cut -c 1-200; }
    frames=$(diff <(grep -vE '^ +at ' "$f") <(grep -vE '^ +at ' "$b/$n") | grep -c '^[<>]')
    echo "QADIFF $set $n input=($(head -1 "$f" | cut -c 1-60)) lines-differing-frames-aside=$frames"
    said "$b/$n" | sed "s/^/QADIFF   base| /" | head -5
    said "$f" | sed "s/^/QADIFF   head| /" | head -5
  done
done
