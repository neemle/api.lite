#!/usr/bin/env bash
# APIL-213 QA round three, one job, throwaway branch only.
set -euo pipefail

readonly HEAD_SHA=a42786ef5596b0645eb24e454e0a2b0c96ea6d2f

root="$PWD"
work="${RUNNER_TEMP:?}"
out="$work/qa-out"
mkdir -p "$out" "$work/nuget"

export APILITE_TEST_IMAGE=apilite-test:local HOST_UID="$(id -u)" HOST_GID="$(id -g)"
docker compose -f docker/test/compose.yml build --quiet tests

git clone -q --no-hardlinks "$root" "$work/head"
git -C "$work/head" checkout -q "$HEAD_SHA"
mkdir -p "$work/head/.dev-data/nuget" "$work/head/qa-out"
python3 qa/apil213/probe3.py "$work/head"

for project in UnitTests IntegrationTests; do
  echo "--- $project start $(date -u +%T)"
  docker run --rm --init --user "$HOST_UID:$HOST_GID" \
    --mount "type=bind,src=$work/head,dst=/src" --mount "type=bind,src=$work/nuget,dst=/src/.dev-data/nuget" \
    --workdir /src --env QA_PROBE_DIR=/src/qa-out apilite-test:local bash -c '
      dotnet test "tests/Neemle.ApiLite.'"$project"'/Neemle.ApiLite.'"$project"'.csproj" -c Release \
        -p:TreatWarningsAsErrors=false --logger "trx;LogFileName='"$project"'.trx" \
        --results-directory /src/qa-out/trx > /src/qa-out/'"$project"'.log 2>&1' \
    && echo "$project exit 0" || echo "$project exit $?"
  grep -E "Passed!|Failed!|error (CS|MSB|NETSDK)|Test Run Aborted" "$work/head/qa-out/$project.log" | sort -u | tail -15 || true
done
cp -r "$work/head/qa-out" "$out/head"

python3 qa/apil213/compare3.py "$out" | tee "$out/summary.txt"
