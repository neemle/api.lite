#!/usr/bin/env bash
# Runs the test stages of this repository in Docker (docs/testing.md). The host runs nothing but docker.
#
#   docker/test/run.sh unit          stage 1: the strict build and every test of tests/Neemle.ApiLite.Tests
#   docker/test/run.sh integration   stage 2: build, runner self-test, pack, PackCheck (package, demo-guard-self-test,
#                                    demo-guard) and the demo's --check against the packed package
#   docker/test/run.sh implemented   stages 1 and 2, in that order
#   docker/test/run.sh all           every stage in rulebook order; a stage that does not exist yet is NOT RUN
#   docker/test/run.sh curl-dev      stage 3 (not implemented yet: APIL-25)
#   docker/test/run.sh curl-prod     stage 6 (not implemented yet: APIL-18)
#   docker/test/run.sh prod          stage 7 (not implemented yet: APIL-18)
#
# Stages run in order and the first failure stops the run: no later stage starts.
# Exit status:
#   0  every requested stage ran and passed
#   1  a stage failed (its own exit status is printed); later stages did not run
#   2  usage error, or refused (run as root, docker missing)
#   3  'all' only: every implemented stage passed, but at least one stage is NOT RUN, so the run is incomplete
#   4  a stage that is not implemented yet was requested by name
# Results: .dev-temp/test-results/<stage>/ (TRX and one log per step). NuGet caches: .dev-data/. Both are gitignored.
set -euo pipefail

readonly EXIT_STAGE_FAILED=1
readonly EXIT_USAGE=2
readonly EXIT_INCOMPLETE=3
readonly EXIT_NOT_IMPLEMENTED=4

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
readonly repo
readonly compose_file="$repo/docker/test/compose.yml"

usage() {
  echo "usage: docker/test/run.sh <unit|integration|implemented|all|curl-dev|curl-prod|prod>"
}

if [ "$#" -ne 1 ]; then
  usage >&2
  exit "$EXIT_USAGE"
fi
readonly target="$1"
case "$target" in
  unit | integration | implemented | all | curl-dev | curl-prod | prod) ;;
  *)
    usage >&2
    exit "$EXIT_USAGE"
    ;;
esac

uid="$(id -u)"
gid="$(id -g)"
readonly uid gid
if [ "$uid" -eq 0 ]; then
  echo "run.sh: refusing to run as root (UID 0): the stages write into the repository as the calling user" >&2
  exit "$EXIT_USAGE"
fi
if ! command -v docker >/dev/null 2>&1; then
  echo "run.sh: docker is not on PATH; the stages run only in Docker" >&2
  exit "$EXIT_USAGE"
fi

# The step that is running. Every command below runs under errexit, so the first one that fails ends the script; this
# trap names it and turns any failure into EXIT_STAGE_FAILED, so a failing tool's own status can never read as one of
# the statuses above.
current=""
on_exit() {
  local status=$?
  if [ "$status" -ne 0 ] && [ -n "$current" ]; then
    echo "=== $current: FAILED (exit $status); later stages NOT RUN" >&2
    exit "$EXIT_STAGE_FAILED"
  fi
}
trap on_exit EXIT

compose() {
  HOST_UID="$uid" HOST_GID="$gid" docker compose -f "$compose_file" "$@"
}

build_image() {
  current="image"
  echo "=== image: build docker/test/Dockerfile"
  compose build --quiet tests
  current=""
}

run_stage() {
  local stage="$1"
  current="stage $stage"
  local results="$repo/.dev-temp/test-results/$stage"
  # Pre-create every mounted folder the container writes, as the host user, and drop this stage's earlier results so
  # nothing stale reads as this run's.
  rm -rf "$results"
  mkdir -p "$results" "$repo/.dev-data/nuget" "$repo/.dev-data/nuget-http" "$repo/artifacts/.demo-packages"
  echo "=== stage $stage: start"
  compose run --rm tests bash docker/test/stage.sh "$stage"
  echo "=== stage $stage: PASS"
  current=""
}

# Drops the earlier results of every stage this run covers before the first one starts, so a stage that does not run
# because an earlier one failed is left with no folder rather than a stale one.
clear_results() {
  local stage
  for stage in "$@"; do
    rm -rf "$repo/.dev-temp/test-results/$stage"
  done
}

not_implemented() {
  echo "=== stage $1: NOT IMPLEMENTED ($2)" >&2
  exit "$EXIT_NOT_IMPLEMENTED"
}

case "$target" in
  curl-dev) not_implemented curl-dev "stage 3, APIL-25" ;;
  curl-prod) not_implemented curl-prod "stage 6, APIL-18" ;;
  prod) not_implemented prod "stage 7, APIL-18" ;;
esac

case "$target" in
  implemented | all) clear_results unit integration ;;
esac
build_image
case "$target" in
  unit | integration)
    run_stage "$target"
    ;;
  implemented)
    run_stage unit
    run_stage integration
    echo "=== implemented: stages unit and integration PASS"
    ;;
  all)
    run_stage unit
    run_stage integration
    echo "=== stage 3a ai-eval: N/A (no §701.7 surface; docs/testing.md)"
    echo "=== stage curl-dev (3): NOT RUN (not implemented: APIL-25)"
    echo "=== stage 4 base-ui: N/A (no UI; docs/testing.md)"
    echo "=== stage 5 ui: N/A (no UI; docs/testing.md)"
    echo "=== stage curl-prod (6): NOT RUN (not implemented: APIL-18)"
    echo "=== stage prod (7): NOT RUN (not implemented: APIL-18)"
    echo "=== all: INCOMPLETE: unit and integration PASS; curl-dev, curl-prod and prod NOT RUN (exit $EXIT_INCOMPLETE)" >&2
    exit "$EXIT_INCOMPLETE"
    ;;
esac
