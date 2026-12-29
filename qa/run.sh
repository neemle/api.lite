#!/usr/bin/env bash
# THROWAWAY (APIL-219 QA): the control and each probe against the MCP and gate tests, inside the SDK container.
# $1 the pristine tree, $2 the tree probed. It reports and never fails: the reader judges each RESULT line.
set -uo pipefail
pristine="$(cd "$1" && pwd)"
tree="$(cd "$2" && pwd)"
mkdir -p "$tree/.dev-temp/home"
all="FullyQualifiedName~Mcp|FullyQualifiedName~PermissionDenial|FullyQualifiedName~HostMemberNames"
all="$all|FullyQualifiedName~GateQuestions|FullyQualifiedName~Golden"
names="FullyQualifiedName~HostMemberNames|FullyQualifiedName~GateQuestions|FullyQualifiedName~Golden"
for name in control q1-access-id-of-another-argument q2-permission-id-of-another-argument q3-no-permission-bound \
    q4-no-permission-resolved p1-name-by-position-outside-mcp p2-name-by-another-factory; do
  echo "=== $name"
  python3 -I qa-kit/qa/mutate.py "$pristine" "$tree" "$name" || { echo "RESULT $name NOT-APPLIED"; continue; }
  git -C "$tree" diff --stat
  case "$name" in p*) filter="$names" ;; *) filter="$all" ;; esac
  log="$(mktemp)"
  docker run --rm --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home -v "$tree:/src" -w /src \
    mcr.microsoft.com/dotnet/sdk:10.0 bash -c "dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj \
    -c Release --logger 'console;verbosity=normal' --filter '$filter'" > "$log" 2>&1
  status=$?
  if ! grep -q '^Total tests' "$log"; then
    grep -E 'error [A-Z]+[0-9]+' "$log" | head -10 | cut -c 1-300
    echo "RESULT $name NO-TESTS-RUN exit=$status"
    continue
  fi
  failed="$(mktemp)"
  grep -E '^  Failed ' "$log" | cut -c 1-220 > "$failed"
  echo "compile errors quoted from generated code: $(grep -cE '\.g\.cs\([0-9]+,[0-9]+\): error CS' "$log")"
  grep -v -i 'golden' "$failed" | head -25
  grep -i 'golden' "$failed"
  grep -A6 -E '^  Failed ' "$log" | grep -E 'Assert\.|Expected:|Actual:|first differing' | head -14 | cut -c 1-220
  grep -E '^Total tests|^ +Passed: |^ +Failed: ' "$log"
  echo "RESULT $name exit=$status failed=$(wc -l < "$failed") failed-not-golden=$(grep -c -i -v 'golden' "$failed")"
done
