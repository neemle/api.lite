#!/usr/bin/env bash
# Runs the test stages of this repository in Docker (docs/testing.md). The host runs nothing but docker.
#
#   docker/test/run.sh unit          stage 1: the runner's shell tests (tests/shell), the strict build and every test
#                                    of tests/Neemle.ApiLite.UnitTests
#   docker/test/run.sh integration   stage 2: build, every test of tests/Neemle.ApiLite.IntegrationTests, runner
#                                    self-test, pack, PackCheck (package, demo-guard-self-test,
#                                    demo-guard) and the demo's --check against the packed package
#   docker/test/run.sh curl-dev      stage 3: pack, build the demo (dev/runtime build), start it and drive every
#                                    route of docker/test/curl/routes.txt with curl (positive, negative and security
#                                    cases); fails when a case fails or a route of the demo has no passing case
#   docker/test/run.sh implemented   stages 1, 2 and 3, in that order
#   docker/test/run.sh all           every stage in rulebook order
#   docker/test/run.sh curl-prod     stage 6: build the production image of the demo (docker/demo/Dockerfile), run it
#                                    and drive it with the stage-3 curl suite, unchanged; then run every stock client of
#                                    docker/test/clients against it and hold each to its pass list
#   docker/test/run.sh prod          stage 7: the same suite against the root docker-compose.yml stack (docker compose
#                                    up --build), after checking what the compose file adds (read-only, capabilities)
#   docker/test/run.sh sast          stage 8: CodeQL (pinned bundle) over the first-party C#, after planted sources prove
#                                    that each required rule class fires; fails at a result of level error
#   docker/test/run.sh leak          stage 9: the dev/runtime build of the demo under a fixed load, its managed heap read
#                                    with dotnet-counters (pinned) after each round; fails when the heap grows (a profile,
#                                    no proof)
#   docker/test/run.sh dast          stage 10: the production image of the demo (as in curl-prod) attacked with OWASP ZAP
#                                    (pinned image) on its own network; fails at an alert of risk High
#
# Stages run in order and the first failure stops the run: no later stage starts.
# Exit status:
#   0  every requested stage ran and passed
#   1  a stage failed (its own exit status is printed); later stages did not run
#   2  usage error, or refused: run as root, an identity that cannot be read, docker missing or unreadable, rootless
#      Docker or user-namespace remapping, or an output folder that is a symbolic link or not a folder
# Results: .dev-temp/test-results/<stage>/ (TRX and one log per step). NuGet caches: .dev-data/. Both are gitignored.
#
# This script changes nothing in the repository itself: it validates, then only starts containers. Deleting earlier
# results, creating the output folders and writing every log happen inside the test container (docker/test/stage.sh),
# where a path swapped for a symbolic link cannot reach the host outside the mounted repository.
set -euo pipefail

readonly EXIT_STAGE_FAILED=1
readonly EXIT_USAGE=2

usage() {
  echo "usage: docker/test/run.sh <unit|integration|implemented|all|curl-dev|curl-prod|prod|sast|dast|leak>"
}

refuse() {
  echo "run.sh: refused: $*" >&2
  exit "$EXIT_USAGE"
}

if [ "$#" -ne 1 ]; then
  usage >&2
  exit "$EXIT_USAGE"
fi
readonly target="$1"
case "$target" in
  unit | integration | implemented | all | curl-dev | curl-prod | prod | sast | dast | leak) ;;
  *)
    usage >&2
    exit "$EXIT_USAGE"
    ;;
esac

# The identity comes from bash itself: EUID is the shell's effective UID, read-only, and no function or PATH entry
# named id can change it. The group comes from id -g and must be a plain number; anything else refuses the run.
case "$EUID" in
  '' | *[!0-9]*) refuse "the effective UID '$EUID' is not a number" ;;
esac
if [ "$EUID" -eq 0 ]; then
  refuse "running as root (UID 0); the stages write into the repository as the calling user"
fi
readonly uid="$EUID"
if ! gid="$(id -g)"; then
  refuse "cannot read the group id (id -g failed)"
fi
case "$gid" in
  '' | *[!0-9]*) refuse "the group id '$gid' from id -g is not a number" ;;
esac
readonly gid

# The sentinel x keeps a newline that ends the folder's name, which a command substitution would drop. A path with a
# newline in it is refused: "worktree<newline>" would be taken for its sibling "worktree".
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd; printf x)"
repo="${repo%x}"
repo="${repo%$'\n'}"
case "$repo" in
  *$'\n'*) refuse "the repository path contains a newline" ;;
esac
readonly repo
readonly compose_file="$repo/docker/test/compose.yml"

# The path of this repository with symbolic links resolved, left in $physical (not printed: a command substitution
# would drop a newline that ends the folder's name, so the sentinel x is used again and such a path is refused).
resolve_physical() {
  physical="$(cd "$repo" && pwd -P; printf x)"
  physical="${physical%x}"
  physical="${physical%$'\n'}"
  case "$physical" in
    *$'\n'*) refuse "the repository path contains a newline" ;;
  esac
}

# path_digest <path>: the first 32 hex digits of the SHA-256 of the path. Refuses when the hash command is missing,
# fails, or does not print a digest of 64 lowercase hex digits.
path_digest() {
  local out
  if command -v sha256sum >/dev/null 2>&1; then
    out="$(printf '%s' "$1" | sha256sum)" || refuse "cannot make the digest of the repository path: sha256sum failed"
  elif command -v shasum >/dev/null 2>&1; then
    out="$(printf '%s' "$1" | shasum -a 256)" || refuse "cannot make the digest of the repository path: shasum failed"
  else
    refuse "cannot make the digest of the repository path: neither sha256sum nor shasum is on PATH"
  fi
  out="${out%% *}"
  case "$out" in
    *[!0-9a-f]*) refuse "the digest of the repository path is not 64 lowercase hex digits" ;;
  esac
  [ "${#out}" -eq 64 ] || refuse "the digest of the repository path is not 64 lowercase hex digits"
  printf '%s' "${out:0:32}"
}

# The one name of the test image of this run: compose.yml builds and runs it under this name (APILITE_TEST_IMAGE) and
# the shell tests start it directly; it is computed once, so every container of the run uses the image the run built.
# In CI (CI is exactly "true", which GitHub Actions sets) the name is the stable apilite-test:local. Anywhere else it
# is apilite-test:<first 32 hex digits of the SHA-256 of this repository's physical path, symbolic links resolved>-<its
# folder name, every byte outside a-z 0-9 . _ - turned into a dash and cut to 40 bytes>, so two worktrees on one host
# never re-tag each other's image. Two runs in the SAME worktree still share one tag and one set of outputs: run one at
# a time per worktree. The SDK the image is built from is named only on the FROM line of docker/test/Dockerfile.
image_name() {
  if [ "${CI:-}" = "true" ]; then
    echo "apilite-test:local"
    return
  fi
  local physical sum name
  resolve_physical
  sum="$(path_digest "$physical")" || exit "$EXIT_USAGE"
  name="$(printf '%s' "${physical##*/}" | LC_ALL=C tr 'A-Z' 'a-z' | LC_ALL=C tr -c 'a-z0-9._-' '-' | cut -c 1-40)"
  echo "apilite-test:$sum-$name"
}
image="$(image_name)"
readonly image

# Every output folder the stages delete or create, outermost first (docker/test/stage.sh checks the same list again,
# inside the container, right before it changes anything; both read it from docker/test/output-dirs.sh). Each must be
# a real folder of the repository or absent: a symbolic link is refused here, before any container starts. This check
# only reads.
# shellcheck source=docker/test/output-dirs.sh
source "$repo/docker/test/output-dirs.sh"
check_output_dirs() {
  local dir
  for dir in $output_dirs; do
    if [ -L "$repo/$dir" ]; then
      refuse "$dir is a symbolic link; the stages write only into real folders of the repository"
    fi
    if [ -e "$repo/$dir" ] && [ ! -d "$repo/$dir" ]; then
      refuse "$dir exists and is not a folder"
    fi
  done
}

# Under rootless Docker or user-namespace remapping, the container's UID is not the host UID, so the files the stages
# write would not belong to the calling user. Neither is supported (docs/testing.md).
check_docker() {
  if ! command -v docker >/dev/null 2>&1; then
    refuse "docker is not on PATH; the stages run only in Docker"
  fi
  local security
  if ! security="$(docker info --format '{{json .SecurityOptions}}')"; then
    refuse "cannot read 'docker info' (is the Docker daemon running?)"
  fi
  case "$security" in
    *name=rootless* | *name=userns*)
      refuse "rootless Docker or user-namespace remapping ($security) is not supported; see docs/testing.md"
      ;;
  esac
}

# The step that is running. Every command below runs under errexit, so the first one that fails ends the script; this
# trap names it and turns any failure into EXIT_STAGE_FAILED, so a failing tool's own status can never read as one of
# the statuses above.
current=""
# The function that stops the production image or the compose stack of stages 6 and 7 (docker/test/prod-target.sh).
target_cleanup=""
on_exit() {
  local status=$?
  if [ -n "$target_cleanup" ]; then $target_cleanup > /dev/null 2>&1 || true; fi
  if [ "$status" -ne 0 ] && [ -n "$current" ]; then
    echo "=== $current: FAILED (exit $status); later stages NOT RUN" >&2
    exit "$EXIT_STAGE_FAILED"
  fi
}
trap on_exit EXIT

compose() {
  APILITE_TEST_IMAGE="$image" HOST_UID="$uid" HOST_GID="$gid" docker compose -f "$compose_file" "$@"
}

# in_container <args...>: docker/test/stage.sh <args...> in a test container, as the calling user.
in_container() {
  compose run --rm tests bash docker/test/stage.sh "$@"
}

build_image() {
  current="image"
  echo "=== image: build docker/test/Dockerfile"
  compose build --quiet tests
  current=""
}

# in_target_container <args...>: docker/test/stage.sh <args...> in a test container as the calling user, on the
# network of the demo's container ($target_container), with the demo's url (its own loopback) in SUITE_BASE.
in_target_container() {
  docker run --rm --init --user "$uid:$gid" --network "container:$target_container" \
    --env "SUITE_BASE=http://127.0.0.1:$demo_port_in_container" \
    --mount "type=bind,src=$repo,dst=/src" --workdir /src "$image" bash docker/test/stage.sh "$@"
}

# log_to <stage> <name>: copies standard input to the console and to the stage's <name>.log.
log_to() {
  compose run --rm -T tests bash docker/test/stage.sh log "$1" "$2"
}

# shell_test <name> <user>: runs tests/shell/<name>.sh in a throwaway container with no network and the repository
# mounted read-only, as the container user the test requires (the root-refusal test needs UID 0 inside the container;
# nothing it does can reach the host). A second container, as the calling user, writes the output into the log.
shell_test() {
  local name="$1" user="$2"
  echo "--- unit/shell-$name: tests/shell/$name.sh as container user $user"
  docker run --rm --network none --user "$user" --workdir /src \
    --mount "type=bind,src=$repo,dst=/src,readonly" \
    "$image" bash "/src/tests/shell/$name.sh" 2>&1 \
    | compose run --rm -T tests bash docker/test/stage.sh log unit "shell-$name"
}

# unit_shell_tests: the shell tests of stage unit, every file of tests/shell, one after the other.
unit_shell_tests() {
  shell_test apil13-result-boundary 1000:1000
  shell_test apil13-root-refusal 0:0
  shell_test apil13-boundary-round-two 1000:1000
  shell_test apil13-stage-boundary 1000:1000
  shell_test apil21-test-image-tag 1000:1000
  shell_test apil21-sdk-info 1000:1000
  shell_test apil21-sdk-log-link 1000:1000
  shell_test apil21-tag-collision 1000:1000
  shell_test apil21-path-refusals 1000:1000
  shell_test apil21-run-sequence 1000:1000
  shell_test apil17-demo-image-policy 1000:1000
  shell_test apil18-prod-stages 1000:1000
  shell_test apil187-sbom-verify 1000:1000
  shell_test apil189-sast-gates 1000:1000
  shell_test apil189-dast-gates 1000:1000
  shell_test apil189-leak-gates 1000:1000
  shell_test apil227-misplaced-linking 1000:1000
  shell_test apil227-expect-delay 1000:1000
  shell_test apil227-linking-argument 1000:1000
  shell_test apil228-publish-warnings 1000:1000
  shell_test apil228-audit-substring 1000:1000
  shell_test stock-clients 1000:1000
  shell_test stock-clients-review-speed 1000:1000
  shell_test stock-clients-review-speed-r2 1000:1000
  shell_test stock-clients-review-security-r3 1000:1000
  shell_test apil274-review-r1-missing-operation 1000:1000
  shell_test apil274-review-r1-runtime-marker 1000:1000
  shell_test apil274-review-r2-retired-placeholder 1000:1000
}

run_stage() {
  local stage="$1"
  current="stage $stage"
  echo "=== stage $stage: start"
  # Drops this stage's earlier results so nothing stale reads as this run's, and creates the folders it writes.
  in_container prepare "$stage"
  # Before the shell tests, so even a run that fails early says which SDK it ran on.
  in_container sdk "$stage"
  if [ "$stage" = unit ]; then unit_shell_tests; fi
  in_container run "$stage"
  echo "=== stage $stage: PASS"
  current=""
}

# run_target_stage <curl-prod|prod>: stage 6 or 7. The target (the production image, or the root compose stack) starts
# on the host's Docker, shows the runtime it resolved to, is probed with its own health check, and the stage-3 suite
# runs against it from a test container on its network. Stage 6 then runs the stock clients (run_stock_clients in
# docker/test/prod-target.sh). The target stops when this run ends.
run_target_stage() {
  local stage="$1"
  current="stage $stage"
  echo "=== stage $stage: start"
  in_container prepare "$stage"
  # shellcheck source=docker/test/prod-target.sh
  source "$repo/docker/test/prod-target.sh"
  if [ "$stage" = curl-prod ]; then start_prod_image; else start_prod_stack; fi
  image_facts 2>&1 | log_to "$stage" image-info
  if [ "$stage" = prod ]; then stack_facts 2>&1 | log_to "$stage" stack-facts; fi
  probe_health "$target_container"
  in_target_container run "$stage"
  if [ "$stage" = curl-prod ]; then run_stock_clients; fi
  $target_cleanup
  target_cleanup=""
  echo "=== stage $stage: PASS"
  current=""
}

# run_dast_stage: stage 10. The production image of the demo starts as in stage 6 and shows what it runs; ZAP
# (docker/test/dast.sh, on the host's Docker, from an image pinned by digest) attacks the demo from a container on its
# network, once for the served API definition and once for the MCP route; the container is removed; then the reports are held to the severity
# floor inside the test container. Only the demo this run started is attacked (dast.sh refuses anything else).
run_dast_stage() {
  local name
  current="stage dast"
  echo "=== stage dast: start"
  in_container prepare dast
  # shellcheck source=docker/test/prod-target.sh
  source "$repo/docker/test/prod-target.sh"
  start_prod_image
  image_facts 2>&1 | log_to dast image-info
  probe_health "$target_container"
  for name in api mcp; do
    bash "$repo/docker/test/dast.sh" attack "$name" "$target_container" "$repo/.dev-temp/test-results/dast" 2>&1 \
      | log_to dast "zap-$name"
  done
  $target_cleanup
  target_cleanup=""
  in_container run dast
  echo "=== stage dast: PASS"
  current=""
}

# Drops the earlier results of every stage this run covers before the first one starts, so a stage that does not run
# because an earlier one failed is left with no folder rather than a stale one.
clear_results() {
  current="results cleanup"
  in_container clean "$@"
  current=""
}

check_output_dirs
check_docker
build_image
case "$target" in
  implemented) clear_results unit integration curl-dev ;;
  all) clear_results unit integration curl-dev curl-prod prod ;;
esac
case "$target" in
  unit | integration | curl-dev | sast | leak)
    run_stage "$target"
    ;;
  curl-prod | prod)
    run_target_stage "$target"
    ;;
  dast)
    run_dast_stage
    ;;
  implemented)
    run_stage unit
    run_stage integration
    run_stage curl-dev
    echo "=== implemented: stages unit, integration and curl-dev PASS"
    ;;
  all)
    run_stage unit
    run_stage integration
    echo "=== stage 3a ai-eval: N/A (no §701.7 surface; docs/testing.md)"
    run_stage curl-dev
    echo "=== stage 4 base-ui: N/A (no UI; docs/testing.md)"
    echo "=== stage 5 ui: N/A (no UI; docs/testing.md)"
    run_target_stage curl-prod
    run_target_stage prod
    echo "=== all: every stage PASS (3a, 4 and 5 are N/A)"
    ;;
esac
