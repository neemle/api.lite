#!/usr/bin/env bash
# Provenance: APIL-18, stages 6 and 7 of docker/test/run.sh (curl-prod, prod).
# The calls run.sh makes for the production image and for the root-compose stack, in order, against a docker that is an
# executable script on PATH (so it also answers when a command is run through env, as the stack's compose is): the
# target is built and started, shows its image, is probed with its own health check, the suite runs on its network,
# and the target is removed or taken down at the end and also when the suite or a check of the stack fails. A stack
# that is not read-only is refused before the suite starts. stage.sh refuses the suite without the demo's url.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
mkdir -p "$fixture/bin"
export APIL18_RECORD="$fixture/record"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# The fake docker: every call is recorded as one line (the compose calls with the two variables of the stack), and
# the answers are the ones the real docker gives, unless APIL18_FAIL names the call that fails: suite or facts.
cat > "$fixture/bin/docker" <<'FAKE'
#!/usr/bin/env bash
echo "$* [port=${APILITE_DEMO_PORT-unset} bind=${APILITE_DEMO_BIND-unset}]" >> "$APIL18_RECORD"
case "$*" in *" -T "*) cat > /dev/null ;; esac
case "$1" in
  info) echo '["name=seccomp,profile=builtin"]' ;;
  inspect)
    case "$*" in
      *ReadonlyRootfs*) echo "${APIL18_FACTS:-readonly=true cap_drop=[ALL] security_opt=[no-new-privileges:true]}" ;;
      *) echo sha256:feed ;;
    esac
    ;;
  image) printf 'DOTNET_VERSION=10.0.1\nASPNET_VERSION=10.0.1\n' ;;
  port) echo 127.0.0.1:49153 ;;
  run)
    case "$*" in *"stage.sh run "*) [ "${APIL18_FAIL:-}" != suite ] || exit 1 ;; esac
    ;;
  compose)
    case "$*" in *" ps "*) echo democid ;; esac
    ;;
esac
exit 0
FAKE
chmod +x "$fixture/bin/docker"

# make_fixture: the scripts run.sh needs, in a repository of their own (its name gives the ident of the run).
make_fixture() {
  fixture_repo="$fixture/worktree"
  mkdir -p "$fixture_repo/docker/test" "$fixture_repo/docker/demo"
  cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$repo/docker/test/prod-target.sh" \
    "$fixture_repo/docker/test/"
  : > "$fixture_repo/docker-compose.yml"
  : > "$fixture_repo/docker/demo/Dockerfile"
}

# run_stage <stage>: run.sh for the stage with the fake docker; the record is $APIL18_RECORD; sets $status.
run_stage() {
  : > "$APIL18_RECORD"
  status=0
  env -u CI PATH="$fixture/bin:$PATH" APILITE_DEMO_BIND=0.0.0.0 bash "$fixture_repo/docker/test/run.sh" "$1" \
    > "$fixture/run.log" 2>&1 || status=$?
}

# line_after <line> <fixed text>: the number of the first recorded call after that line that holds the text, 0 if none.
line_after() {
  { grep -nF -- "$2" "$APIL18_RECORD" || true; } |
    awk -F : -v after="$1" '$1 > after {print $1; found = 1; exit} END {if (!found) print 0}'
}

# in_order <text>...: every text is in a recorded call, each after the one before.
in_order() {
  local text at last=0
  for text in "$@"; do
    at="$(line_after "$last" "$text")"
    if [ "$at" -eq 0 ]; then
      fail "'$text' is not recorded after line $last; calls:
$(cat "$APIL18_RECORD")"
      return 0
    fi
    last="$at"
  done
}

# last_call_is <text>: the last recorded call starts with the text.
last_call_is() {
  case "$(tail -n 1 "$APIL18_RECORD")" in "$1"*) return 0 ;; *) return 1 ;; esac
}

make_fixture
# The ident of run.sh: the first 12 hex digits of the SHA-256 of the physical path of the repository.
ident="$(printf '%s' "$(cd "$fixture_repo" && pwd -P)" | sha256sum | cut -c 1-12)"
container="apilite-curl-prod-$ident"
stack="apilite-prod-$ident"

run_stage curl-prod
[ "$status" -eq 0 ] || fail "curl-prod: exit $status: $(tail -n 3 "$fixture/run.log")"
base="--env SUITE_BASE=http://127.0.0.1:8080"
in_order "stage.sh prepare curl-prod" \
  "build --quiet -f $fixture_repo/docker/demo/Dockerfile -t apilite-demo-test:$ident" \
  "run --detach --name $container apilite-demo-test:$ident" "stage.sh log curl-prod image-info" \
  "exec $container ./ApiLiteDemo --health" "--network container:$container $base" "rm -f $container"
last_call_is "rm -f $container " || fail "curl-prod: the container was left"
grep -qF "stage.sh run curl-prod" "$APIL18_RECORD" || fail "curl-prod: the stage was not run"

APIL18_FAIL=suite run_stage curl-prod
[ "$status" -eq 1 ] || fail "curl-prod with a failing suite: exit $status, not 1"
last_call_is "rm -f $container " || fail "a failed suite left the container"

run_stage prod
[ "$status" -eq 0 ] || fail "prod: exit $status: $(tail -n 3 "$fixture/run.log")"
compose="compose -p $stack -f $fixture_repo/docker-compose.yml"
in_order "stage.sh prepare prod" "$compose up --build --detach" "ps --quiet demo" "stage.sh log prod image-info" \
  "stage.sh log prod stack-facts" "exec democid ./ApiLiteDemo --health" "--network container:democid $base" \
  "$compose down"
grep -F -- "up --build --detach" "$APIL18_RECORD" | grep -qF "[port=0 bind=unset]" ||
  fail "prod: the stack did not start with a free host port and the file's own bind address"

APIL18_FACTS='readonly=false cap_drop=[ALL] security_opt=[no-new-privileges:true]' run_stage prod
[ "$status" -eq 1 ] || fail "prod with a writable stack: exit $status, not 1"
if grep -qF "stage.sh run prod" "$APIL18_RECORD"; then
  fail "prod: the suite ran on a stack that is not read-only"
fi
last_call_is "$compose down " || fail "prod: the stack was left up"

# stage.sh: the suite is refused without the demo's url, and sdk (which runs dotnet) is not for these stages.
mkdir -p "$fixture/stage/docker/test"
cp -R "$repo/docker/test/curl" "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" \
  "$fixture/stage/docker/test/"
bash "$fixture/stage/docker/test/stage.sh" prepare prod > /dev/null 2>&1 || fail "stage.sh prepare prod failed"
status=0
env -u SUITE_BASE bash "$fixture/stage/docker/test/stage.sh" run prod > "$fixture/stage.log" 2>&1 || status=$?
[ "$status" -ne 0 ] || fail "stage.sh run prod passed without SUITE_BASE"
grep -q 'SUITE_BASE' "$fixture/stage.log" || fail "stage.sh run prod did not name SUITE_BASE"

[ "$failures" -eq 0 ]
echo "PASS apil18-prod-stages: run.sh starts, probes, tests and removes the production image and the compose stack"
