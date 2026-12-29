#!/usr/bin/env bash
# APIL-213 QA round two, one job, throwaway branch only: does anything still pass on a fixture that does not compile.
set -euo pipefail

readonly HEAD_SHA=67280627d29252e6958842263978757612bf7c06
readonly MUTANT_SHA=291819adb4c9baadf7c1d60ce6abca091eb94a06

root="$PWD"
work="${RUNNER_TEMP:?}"
out="$work/qa-out"
nuget="$work/nuget"
mkdir -p "$out" "$nuget"

export APILITE_TEST_IMAGE=apilite-test:local HOST_UID="$(id -u)" HOST_GID="$(id -g)"
docker compose -f docker/test/compose.yml build --quiet tests

tree() {
  git clone -q --no-hardlinks "$root" "$work/$1"
  git -C "$work/$1" checkout -q "$HEAD_SHA"
  mkdir -p "$work/$1/.dev-data/nuget" "$work/$1/qa-out"
}

# suite <tree> <filter or empty>
suite() {
  local name="$1" filter="$2"
  for project in UnitTests IntegrationTests; do
    echo "--- $name $project start $(date -u +%T)"
    docker run --rm --init --user "$HOST_UID:$HOST_GID" \
      --mount "type=bind,src=$work/$name,dst=/src" --mount "type=bind,src=$nuget,dst=/src/.dev-data/nuget" \
      --workdir /src --env QA_PROBE_DIR=/src/qa-out --env "QA_FILTER=$filter" \
      apilite-test:local bash -c '
        args=()
        if [ -n "$QA_FILTER" ]; then args=(--filter "$QA_FILTER"); fi
        dotnet test "tests/Neemle.ApiLite.'"$project"'/Neemle.ApiLite.'"$project"'.csproj" -c Release \
          -p:TreatWarningsAsErrors=false "${args[@]}" --logger "trx;LogFileName='"$project"'.trx" \
          --results-directory /src/qa-out/trx > /src/qa-out/'"$project"'.log 2>&1' \
      && echo "$name $project exit 0" || echo "$name $project exit $?"
    grep -E "Passed!|Failed!|error (CS|MSB|NETSDK)|Test Run Aborted" "$work/$name/qa-out/$project.log" | tail -8 || true
  done
  cp -r "$work/$name/qa-out" "$out/$name"
}

git show "$MUTANT_SHA:.github/workflows/break_fragments.py" > "$work/break_fragments.py"

tree scan
python3 qa/apil213/probe2.py "$work/scan" scan
suite scan ""

# The classes whose fixtures hold an MCP host, and any class that names a shared fragment.
classes="$( { ls "$out/scan/in" | sed 's/__.*//'; python3 qa/apil213/splice.py "$work/scan" classes | tr ',' '\n'; } \
  | grep -v '^unknown$' | sort -u | paste -sd, -)"
echo "classes: $classes"
filter="$(python3 -c 'import sys; print("|".join("FullyQualifiedName~." + c + "." for c in sys.argv[1].split(",")))' "$classes")"

tree broken
(cd "$work/broken" && python3 "$work/break_fragments.py")
suite broken "$filter"

tree thrown
(cd "$work/thrown" && python3 "$work/break_fragments.py")
python3 qa/apil213/probe2.py "$work/thrown" throw
suite thrown "$filter"

python3 qa/apil213/compare2.py "$out" | tee "$out/summary.txt"
