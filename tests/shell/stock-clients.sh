#!/usr/bin/env bash
# Provenance: APIL-243, the stock-client step of stage 6 (curl-prod) of docker/test/run.sh.
# run.sh runs against a fake docker on PATH; a client folder of the fixture says what its container prints and how it
# ends. A planted failing client is red for its reason (AC4), and so is a listed case that did not run, a result other
# than the listed expected failure, a client that does not build, start or end, and a broken folder. With no client
# folder the stage makes the calls it made before. A client container gets one internal network and the demo's name on
# it, nothing else, is removed before the demo, and is named after its worktree.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
export STOCK_RECORD="$fixture/record" STOCK_TAR="$fixture/good.tar"
mkdir -p "$fixture/bin" "$fixture/tree/app"
: > "$fixture/tree/app/ApiLiteDemo"
tar -cf "$fixture/good.tar" -C "$fixture/tree" app

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# The fake docker. Every call is one line of the record. A client container is apilite-client-<ident>-<name>, and the
# folder of <name> in the fixture ($STOCK_REPO) holds what it prints (fake-output), its exit status (fake-status) and,
# as empty files, that it never ends (fake-running), does not build (fake-build-fails) or start (fake-start-fails), or
# that docker fails to say whether it runs (fake-inspect-fails), to give its output (fake-logs-fail) or to remove it
# once it ran (fake-rm-fails).
cat > "$fixture/bin/docker" << 'FAKE'
#!/usr/bin/env bash
echo "$*" >> "$STOCK_RECORD"
last="${@: -1}"
folder="$STOCK_REPO/docker/test/clients/${last#apilite-client-*-}"
case "$1" in
  info) echo '["name=seccomp,profile=builtin"]' ;;
  inspect)
    case "$*" in
      *State.Running*)
        [ ! -e "$folder/fake-inspect-fails" ] || exit 1
        if [ -e "$folder/fake-running" ]; then echo true; else echo false; fi
        ;;
      *State.ExitCode*) cat "$folder/fake-status" ;;
      *Healthcheck*) printf 'CMD\n./ApiLiteDemo\n--health\n' ;;
      *ReadonlyRootfs*) echo 'readonly=true cap_drop=[ALL] security_opt=[no-new-privileges:true]' ;;
      *) echo sha256:feed ;;
    esac
    ;;
  image)
    case "$*" in
      *Healthcheck*) echo '["CMD","./ApiLiteDemo","--health"]' ;;
      *) echo x ;;
    esac
    ;;
  export) cat "$STOCK_TAR" ;;
  port) echo 127.0.0.1:49153 ;;
  logs)
    cat "$folder/fake-output"
    : > "$folder/fake-ran"
    [ ! -e "$folder/fake-logs-fail" ] || exit 1
    ;;
  rm)
    case "$last" in apilite-client-*) rm -f "$STOCK_REPO/left-client" ;; esac
    if [ -e "$folder/fake-rm-fails" ] && [ -e "$folder/fake-ran" ]; then exit 1; fi
    ;;
  network)
    # as docker does: no second network of one name, and none goes while a container is on it
    case "$2" in
      create) [ ! -e "$STOCK_REPO/left-network" ] || exit 1 ;;
      rm)
        [ ! -e "$STOCK_REPO/left-client" ] || exit 1
        rm -f "$STOCK_REPO/left-network"
        ;;
      inspect) cat "$STOCK_REPO/addresses" 2> /dev/null || echo '[{"Subnet":"172.19.0.0/16"}]' ;;
    esac
    ;;
  build) [ ! -e "$last/fake-build-fails" ] || exit 1 ;;
  run)
    case "$*" in
      *"--name apilite-client-"*)
        name="${last#apilite-client-}"
        [ ! -e "$STOCK_REPO/docker/test/clients/${name%:*}/fake-start-fails" ] || exit 125
        ;;
    esac
    ;;
  compose)
    case "$*" in
      *" ps "*) echo democid ;;
      *" -T "*) cat ;;
    esac
    ;;
esac
exit 0
FAKE
chmod +x "$fixture/bin/docker"

# worktree <name>: a repository of its own with the scripts run.sh needs; sets $fixture_repo, $ident, $demo, $network.
worktree() {
  fixture_repo="$fixture/$1"
  mkdir -p "$fixture_repo/docker/test" "$fixture_repo/docker/demo"
  cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$repo/docker/test/prod-target.sh" \
    "$fixture_repo/docker/test/"
  : > "$fixture_repo/docker-compose.yml"
  : > "$fixture_repo/docker/demo/Dockerfile"
  # the fixture's copy waits 2 s for a client, not 120
  sed -i 's/^client_deadline_seconds=120$/client_deadline_seconds=2/' "$fixture_repo/docker/test/prod-target.sh"
  grep -qx 'client_deadline_seconds=2' "$fixture_repo/docker/test/prod-target.sh" || fail "the deadline is not 120 s"
  ident="$(printf '%s' "$(cd "$fixture_repo" && pwd -P)" | sha256sum | cut -c 1-12)"
  demo="apilite-curl-prod-$ident"
  network="apilite-clients-$ident"
  isolated="-o com.docker.network.bridge.gateway_mode_ipv4=isolated"
  isolated+=" -o com.docker.network.bridge.gateway_mode_ipv6=isolated"
  create="network create --internal $isolated $network"
}

# client <name> <pass list> <output> <exit status>: a client folder of the fixture; \n in the texts ends a line.
client() {
  local folder="$fixture_repo/docker/test/clients/$1"
  mkdir -p "$folder"
  : > "$folder/Dockerfile"
  printf '%b' "$2" > "$folder/pass.txt"
  printf '%b' "$3" > "$folder/fake-output"
  echo "$4" > "$folder/fake-status"
}

no_clients() { rm -rf "$fixture_repo/docker/test/clients"; }

# run_stage <stage>: run.sh with the fake docker; the record is $STOCK_RECORD, the output $fixture/run.log.
run_stage() {
  : > "$STOCK_RECORD"
  status=0
  env -u CI PATH="$fixture/bin:$PATH" STOCK_REPO="$fixture_repo" bash "$fixture_repo/docker/test/run.sh" "$1" \
    > "$fixture/run.log" 2>&1 || status=$?
}

said() { grep -qF -- "$1" "$fixture/run.log"; }
called() { grep -qF -- "$1" "$STOCK_RECORD"; }
line_of() { { grep -nxF -- "$1" "$STOCK_RECORD" || true; } | head -n 1 | cut -d : -f 1; }

# last_of <whole call>: the number of the last record line that is the call, 0 if none.
last_of() { { grep -nxF -- "$1" "$STOCK_RECORD" || true; } | awk -F : '{n = $1} END {print n + 0}'; }

# removed <label> <client>...: the run ends by removing each client, then the demo, then their network.
removed() {
  local label="$1" name want=""
  shift
  for name in "$@"; do
    want+="rm -f apilite-client-$ident-$name"$'\n'
  done
  want+="rm -f $demo"$'\n'"network rm $network"
  [ "$(tail -n "$(($# + 2))" "$STOCK_RECORD")" = "$want" ] || fail "$label: the run did not end with
$want
but with
$(tail -n "$(($# + 2))" "$STOCK_RECORD")"
}

# in_order <whole call>...: each call is recorded, after the one before it.
in_order() {
  local call at last=0
  for call in "$@"; do
    at="$({ grep -nxF -- "$call" "$STOCK_RECORD" || true; } | awk -F : -v after="$last" '$1 > after {print $1; exit}')"
    if [ -z "$at" ]; then
      fail "'$call' is not recorded after line $last; calls:
$(cat "$STOCK_RECORD")"
      return 0
    fi
    last="$at"
  done
}

green() {
  run_stage curl-prod
  [ "$status" -eq 0 ] || fail "$1: exit $status, not 0: $(tail -n 8 "$fixture/run.log")"
}

# red <label> <text the output must hold>...: the stage fails, says each text, and still removes the demo.
red() {
  local label="$1" text
  shift
  run_stage curl-prod
  [ "$status" -eq 1 ] || fail "$label: exit $status, not 1: $(tail -n 8 "$fixture/run.log")"
  for text in "$@"; do
    said "$text" || fail "$label: the output lacks '$text': $(cat "$fixture/run.log")"
  done
  [ "$(last_of "rm -f $demo")" -gt "$(last_of "run --detach --name $demo apilite-demo-test:$ident")" ] ||
    fail "$label: the demo was left running"
}

worktree worktree

# --- AC2: with no client folder the stage makes the same calls, with or without the clients folder and its README
no_clients
green "no clients folder"
# sorted: the calls of the two halves of a pipeline are recorded in either order
sort "$STOCK_RECORD" > "$fixture/without"
grep -q '^network ' "$STOCK_RECORD" && fail "a network call with no client"
[ "$(tail -n 1 "$STOCK_RECORD")" = "rm -f $demo" ] || fail "no client: the demo is not removed last"
mkdir -p "$fixture_repo/docker/test/clients"
: > "$fixture_repo/docker/test/clients/README"
green "a README only"
sort "$STOCK_RECORD" > "$fixture/readme"
cmp -s "$fixture/readme" "$fixture/without" || fail "a README alone changes the calls:
$(diff "$fixture/without" "$fixture/readme")"

# --- AC1, AC5, AC6: a passing client, on an internal network with the demo, removed before the demo
client ws '# cases\n\necho\n  close-1008  \n' 'connecting\nPASS echo\nPASS close-1008\n' 0
green "a passing client"
said "stock-client ws: passed (2 listed case(s), 0 of them expected to fail)" ||
  fail "no verdict: $(cat "$fixture/run.log")"
container="apilite-client-$ident-ws"
start="run --detach --name $container --network $network --cap-drop ALL --security-opt no-new-privileges"
for proxy in HTTP_PROXY http_proxy HTTPS_PROXY https_proxy FTP_PROXY ftp_proxy NO_PROXY no_proxy ALL_PROXY all_proxy; do
  start+=" --env $proxy="
done
start+=" --env SERVER_HOST=demo apilite-client-ws:$ident"
in_order "$create" "network inspect --format {{json .IPAM.Config}} $network" \
  "network connect --alias demo $network $demo" \
  "build --progress=plain -t apilite-client-ws:$ident $fixture_repo/docker/test/clients/ws" "$start" \
  "logs $container" "rm -f $container" "rm -f $demo" "network rm $network"
removed "a passing client" ws
[ "$(grep -c -- "--name apilite-client-" "$STOCK_RECORD")" = 1 ] || fail "the client was not started exactly once"
[ "$(grep -c '^network create' "$STOCK_RECORD")" = 1 ] || fail "not exactly one network"
suite="$(grep -n 'stage.sh run curl-prod' "$STOCK_RECORD" | cut -d : -f 1)"
made="$(line_of "$create")"
[ -n "$suite" ] && [ -n "$made" ] && [ "$suite" -lt "$made" ] || fail "the clients did not run after the suite"
said "PASS echo" || fail "the client's output is not logged"
called "stage.sh log curl-prod client-ws" || fail "no client log"
called "stage.sh log curl-prod build-client-ws" || fail "no build log"

# the clients belong to stage 6 only
run_stage prod
[ "$status" -eq 0 ] || fail "prod with a client folder: exit $status: $(tail -n 8 "$fixture/run.log")"
if called "apilite-client" || called "network create"; then fail "stage prod ran a stock client"; fi

# --- AC4: the planted failing client is red for its reason
client ws 'echo\n' 'FAIL echo the server answered 404\n' 1
red "a failing case" "stock-client ws: case 'echo' failed: the server answered 404"
removed "a failing case" ws

# --- AC1: a listed case that did not run is red, and so is a client that says nothing
client ws 'echo\nsecond\n' 'PASS echo\n' 0
red "a listed case that did not run" "stock-client ws: listed case 'second' did not run"
client ws 'echo\n' '' 0
red "no result at all" "stock-client ws: listed case 'echo' did not run"
client ws 'echo\n' 'PASS echoes\n' 0
red "another case's name" "stock-client ws: listed case 'echo' did not run"
client ws 'echo\n' 'PASS echo\nFAIL other broke\n' 1
red "an unlisted case that failed" "stock-client ws: case 'other' failed: broke"

# the exit status has to agree with the results
client ws 'echo\n' 'PASS echo\n' 137
red "a crash" "stock-client ws: the client ended with status 137"
client ws 'echo\n' 'PASS echo\n' 1
red "status 1 with no failed case" "stock-client ws: the client exited 1 with no failed case"
client ws 'expect-fail echo no\n' 'FAIL echo no\n' 0
red "status 0 with a failed case" "stock-client ws: the client exited 0 with a failed case"

# --- AC3: an expected failure passes with its exact reason and nothing else
client ws 'echo\nexpect-fail big  frame of 2 MB refused\n' 'PASS echo\nFAIL big frame of 2 MB refused\n' 1
green "the expected failure"
said "stock-client ws: passed (2 listed case(s), 1 of them expected to fail)" || fail "expected failure: no verdict"
client ws 'expect-fail big frame of 2 MB refused\n' 'FAIL big frame of 2 MB refused by the proxy\n' 1
red "another reason" \
  "case 'big' failed for 'frame of 2 MB refused by the proxy', not for the listed reason 'frame of 2 MB refused'"
client ws 'expect-fail big frame of 2 MB refused\n' 'FAIL big\n' 1
red "no reason" "case 'big' failed for '', not for the listed reason 'frame of 2 MB refused'"
client ws 'expect-fail big frame of 2 MB refused\n' 'PASS big\n' 0
red "an expected failure that passed" "case 'big' passed; the list expects it to fail: frame of 2 MB refused"
client ws 'echo\nexpect-fail big refused\n' 'PASS echo\n' 0
red "an expected failure that did not run" "stock-client ws: listed case 'big' did not run"

# --- a pass list that says nothing, or says it wrongly
client ws '# nothing\n' 'PASS echo\n' 0
red "an empty pass list" "stock-client ws: pass.txt lists no case"
client ws '' 'PASS echo\n' 0
red "a pass list of no bytes" "stock-client ws: pass.txt lists no case"
client ws 'echo extra\n' 'PASS echo\n' 0
red "two words" "stock-client ws: pass.txt: not one case name: echo extra"
client ws 'expect-fail big\n' 'FAIL big\n' 1
red "an expected failure with no reason" "stock-client ws: pass.txt: expect-fail needs a case and its reason"
client ws 'echo\nexpect-fail echo no\n' 'PASS echo\n' 0
red "a case listed twice" "stock-client ws: pass.txt: lists 'echo' twice"
client ws 'echo\n' 'PASS echo quickly\n' 0
red "a PASS line with more than the case" "stock-client ws: not a result line: PASS echo quickly"
client ws 'echo\n' 'PASS echo\nPASS echo\n' 0
red "a case with two results" "stock-client ws: case 'echo' printed more than one result"
client ws 'expect-fail big no\n' 'FAIL big no\nFAIL big no\n' 1
red "an expected failure with two results" "stock-client ws: case 'big' printed more than one result"

# --- what docker fails to say or do is not taken for a pass
for fault in "fake-inspect-fails|docker could not say whether the client ended" \
  "fake-logs-fail|docker could not give its whole output" \
  "fake-rm-fails|its container could not be removed"; do
  no_clients
  client ws 'echo\n' 'PASS echo\n' 0
  : > "$fixture_repo/docker/test/clients/ws/${fault%%|*}"
  red "${fault%%|*}" "stock-client ws: ${fault#*|}"
  said "stock-client ws: passed" && fail "${fault%%|*}: the client is also said to have passed"
  removed "${fault%%|*}" ws
done
no_clients

# --- a client that does not end, build or start; every other client still runs
client ws 'echo\n' 'PASS echo\n' 0
: > "$fixture_repo/docker/test/clients/ws/fake-running"
red "a client that does not end" "stock-client ws: the client did not end within its deadline"
removed "a client that does not end" ws

no_clients
client broken 'echo\n' 'PASS echo\n' 0
client ws 'echo\n' 'PASS echo\n' 0
: > "$fixture_repo/docker/test/clients/broken/fake-build-fails"
red "a client that does not build" "stock-client broken: its image did not build" "stock-client ws: passed"
called "--name apilite-client-$ident-broken" && fail "a client that did not build was started"
rm "$fixture_repo/docker/test/clients/broken/fake-build-fails"
: > "$fixture_repo/docker/test/clients/broken/fake-start-fails"
red "a client that does not start" "stock-client broken: its container did not start" "stock-client ws: passed"
removed "a client that does not start" broken ws
client broken 'echo\n' 'FAIL echo first of two\n' 1
rm "$fixture_repo/docker/test/clients/broken/fake-start-fails"
red "a failing client before a passing one" "stock-client broken: case 'echo' failed: first of two" \
  "stock-client ws: passed"

# --- CRLF line ends are read as LF, in the pass list and in the client's output
no_clients
client ws '# cases\r\n\r\necho\r\nexpect-fail big refused\r\n' 'PASS echo\nFAIL big refused\n' 1
green "a CRLF pass list"
client ws 'echo\nexpect-fail big refused\n' 'PASS echo\r\nFAIL big refused\r\n' 1
green "CRLF result lines"
client ws 'echo\r\nexpect-fail big refused\r\n' 'PASS echo\r\nFAIL big refused\r\n' 1
green "CRLF on both sides"

# --- what a killed run left behind goes before the network is made: a client still on it, and the network
client ws 'echo\n' 'PASS echo\n' 0
: > "$fixture_repo/left-network"
: > "$fixture_repo/left-client"
green "after a run that was killed"
in_order "rm -f apilite-client-$ident-ws" "network rm $network" "$create"
rm -f "$fixture_repo/left-network" "$fixture_repo/left-client"

# --- a network with an address of the Docker host, or one that cannot be read, gets no client
for addresses in '[{"Subnet":"172.19.0.0/16","Gateway":"172.19.0.1"}]' \
  '[{"Subnet":"172.19.0.0/16"},{"Subnet":"fd00:1::/64","Gateway":"fd00:1::1"}]' ''; do
  echo "$addresses" > "$fixture_repo/addresses"
  red "the addresses '$addresses'" "stock clients' network"
  called "build --progress=plain" && fail "'$addresses': a client was built"
  called "network connect" && fail "'$addresses': the demo was put on the network"
  removed "the addresses '$addresses'" ws
done
rm "$fixture_repo/addresses"

# --- a broken folder is red before any client is built
for breaking in "rm ws/Dockerfile|stock client folder 'ws' has no Dockerfile" \
  "rm ws/pass.txt|stock client folder 'ws' has no pass.txt" \
  "mv ws Ws_1|stock client folder 'Ws_1' is not lower-case letters, digits and dashes"; do
  no_clients
  client ws 'echo\n' 'PASS echo\n' 0
  # shellcheck disable=SC2086  # the command is words on purpose
  (cd "$fixture_repo/docker/test/clients" && ${breaking%%|*})
  red "${breaking%%|*}" "${breaking#*|}"
  called "build --progress=plain" && fail "${breaking%%|*}: a client was built"
done

# --- AC7: the names of one worktree's containers, images and network are not another's
no_clients
client ws 'echo\n' 'PASS echo\n' 0
green "the first worktree"
first="$ident"
worktree worktree2
client ws 'echo\n' 'PASS echo\n' 0
green "the second worktree"
[ "$ident" != "$first" ] || fail "two worktrees have one ident"
called "$first" && fail "the second worktree names something of the first: $(grep -F "$first" "$STOCK_RECORD")"
called "apilite-client-$ident-ws" || fail "the second worktree's client is not named after it"

[ "$failures" -eq 0 ]
echo "PASS stock-clients: every client folder runs against the demo on an internal network and is held to its pass list"
