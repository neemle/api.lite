#!/usr/bin/env bash
# APIL-213 QA probe, one job: base and head instrumented alike, then the head with its shared fragments broken.
# Throwaway branch only.
set -euo pipefail

readonly HEAD_SHA=cf31401d69bf5df17ecdf14a81033b1b2bd6de5a
readonly BASE_SHA=b32c2e5f4a97bc0998d6a5b78694a35d0ac38fc6

root="$PWD"
work="${RUNNER_TEMP:?}"
out="$work/qa-out"
nuget="$work/nuget"
mkdir -p "$out" "$nuget"

export APILITE_TEST_IMAGE=apilite-test:local HOST_UID="$(id -u)" HOST_GID="$(id -g)"
docker compose -f docker/test/compose.yml build --quiet tests

tree() {
  git clone -q --no-hardlinks "$root" "$work/$1"
  git -C "$work/$1" checkout -q "$2"
  mkdir -p "$work/$1/.dev-data/nuget" "$work/$1/qa-out"
}

# suite <tree> <filter or empty>
suite() {
  local name="$1" filter="$2"
  for project in UnitTests IntegrationTests; do
    echo "--- $name $project start $(date -u +%T)"
    docker run --rm --init --user "$HOST_UID:$HOST_GID" \
      --mount "type=bind,src=$work/$name,dst=/src" --mount "type=bind,src=$nuget,dst=/src/.dev-data/nuget" \
      --workdir /src --env QA_PROBE_DIR=/src/qa-out --env "QA_SPLICE_CLASSES=$classes" --env "QA_FILTER=$filter" \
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

tree head "$HEAD_SHA"
tree base "$BASE_SHA"
classes="$(python3 qa/apil213/splice.py "$work/head" classes)"
echo "$classes" > "$out/splice.txt"
echo "splice classes: $classes"

python3 qa/apil213/probe.py "$work/head"
python3 qa/apil213/probe.py "$work/base"
suite head ""
suite base ""

filter="$(python3 -c 'import sys; print("|".join("FullyQualifiedName~." + c + "." for c in sys.argv[1].split(",")))' "$classes")"
for mode in syntax semantic; do
  tree "$mode" "$HEAD_SHA"
  python3 qa/apil213/splice.py "$work/$mode" "$mode"
  if [ "$mode" = syntax ]; then suite "$mode" ""; else suite "$mode" "$filter"; fi
done

python3 qa/apil213/compare.py "$out" | tee "$out/summary.txt"
