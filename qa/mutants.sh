#!/usr/bin/env bash
# THROWAWAY (APIL-220 QA): each mutant against the Mcp tests, then, if they stay green, the whole unit and
# integration suites. A verdict is RED only by failing tests, never by a build error.
set -uo pipefail
tree=mut
unit=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
integration=tests/Neemle.ApiLite.IntegrationTests/Neemle.ApiLite.IntegrationTests.csproj
rm "$tree"/tests/Neemle.ApiLite.UnitTests/Qa*Tests.cs

run() { # label, project, filter
  local log status
  log="$(mktemp)"
  local f=""
  [ -n "$3" ] && f="--filter '$3'"
  bash head/qa/dotnet.sh "$tree" "dotnet test $2 -c Release --logger 'console;verbosity=normal' $f" > "$log" 2>&1
  status=$?
  grep -E '^  Failed |error [A-Z]+[0-9]+|^Total tests|^ +Passed: |^ +Failed: ' "$log" | head -14 | cut -c 1-240
  if ! grep -q '^Total tests' "$log"; then tail -20 "$log"; echo "VERDICT $1 NO-TESTS-RUN"; return 2; fi
  if [ "$status" -eq 0 ]; then echo "VERDICT $1 GREEN $(grep -E '^Total tests' "$log")"; return 0; fi
  echo "VERDICT $1 RED failed=$(grep -cE '^  Failed ' "$log") $(grep -E '^Total tests' "$log")"
  return 1
}

run "control unit" "$unit" ""
for name in q1-demand-list-lost q2-demand-marked-lost q3-rules-lost q4-validated-lost q5-parameter-doc-lost \
  q6-map-role-lost q7-caller-role-lost q8-pat-role-lost; do
  git -C "$tree" show HEAD:src/Neemle.ApiLite.Generator/ArgumentPlan.cs > "$tree/src/Neemle.ApiLite.Generator/ArgumentPlan.cs"
  python3 -I head/qa/mutate.py "$tree" "$name" || { echo "VERDICT $name ANCHOR-MISSING"; continue; }
  run "$name mcp" "$unit" "FullyQualifiedName~Mcp"
  if [ $? -eq 0 ]; then
    run "$name unit" "$unit" ""
    if [ $? -eq 0 ]; then run "$name integration" "$integration" ""; fi
  fi
done
exit 0
