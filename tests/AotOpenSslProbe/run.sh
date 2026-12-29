#!/usr/bin/env bash
# APIL-227: the NativeAOT publish of docker/demo/Dockerfile, unedited, and what of it needs OpenSSL. A static musl
# executable cannot load libssl at run time, so a publish that does not link OpenSSL in ends the process at the first
# call into System.Security.Cryptography (all but the managed members) or at the first TLS connection. Three images are
# built with that Dockerfile and every check runs in a container of its own:
#   A  the demo as it is, the shipped image: the requests that hash or sign, and the demo's --check
#   B  one use of one API per process (Api.cs standing where the demo stands)
#   C  the demo with its event type also delivered by webhook (two edits of Program.cs): events/subscribe signs and
#      posts over HTTPS to a receiver (Receiver.cs) that checks the signature; with and without a CA bundle
# Every check runs, then the script fails if one did. CI runs it (job 6 curl-prod). It needs docker and curl.
# usage: tests/AotOpenSslProbe/run.sh
set -euo pipefail
unset CDPATH

probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$probe/../.." && pwd)"
work="$(mktemp -d)"
readonly probe repo work
readonly sdk="mcr.microsoft.com/dotnet/sdk:10.0"
readonly run="apilite-openssl-$$"
readonly server="$run-server" receiver="$run-receiver" network="$run-net"
readonly shipped="$run:shipped" single="$run:single" webhook="$run:webhook" builder="$run:builder"
failures=0

cleanup() {
  docker rm -f "$server" "$receiver" > /dev/null 2>&1 || true
  docker network rm "$network" > /dev/null 2>&1 || true
  docker image rm "$shipped" "$single" "$webhook" "$builder" > /dev/null 2>&1 || true
  rm -rf "$work" 2> /dev/null || true
}
trap cleanup EXIT

pass() { echo "PASS $*"; }
fail() {
  echo "FAIL $*"
  failures=$((failures + 1))
}

# context <folder>: the library sources and the shared build files, as docker/demo/Dockerfile reads them.
context() {
  local sources
  mkdir -p "$1/demo"
  sources="$(cd "$repo" && find src \( -name bin -o -name obj -o -name .dev-data -o -name .dev-temp \) -prune -o -print)"
  tar -C "$repo" --no-recursion -cf - -T - <<<"$sources" | tar -C "$1" -xf -
  cp "$repo/Directory.Build.props" "$repo/global.json" "$repo/nuget.config" "$repo/README.md" "$repo/LICENSE" \
    "$repo/.dockerignore" "$1/"
  cp "$repo/demo/Directory.Build.props" "$repo/demo/Directory.Build.targets" "$1/demo/"
}

# build <image tag> <context folder>
build() {
  echo "+ docker build -f docker/demo/Dockerfile -t $1 $2"
  docker build --quiet -f "$repo/docker/demo/Dockerfile" -t "$1" "$2" > /dev/null
}

echo "--- the three images"
build "$shipped" "$repo"
# What the build stage of that image holds of the packages StaticOpenSslLinking needs, with their licences: the log is
# the record of the OpenSSL that the executable of this run carries. This second build takes the stage from the cache;
# the list counts only when the stage holds the very executable the image ships.
docker build --quiet --target build -f "$repo/docker/demo/Dockerfile" -t "$builder" "$repo" > /dev/null
docker rm -f "$server" > /dev/null 2>&1 || true
docker create --name "$server" "$shipped" > /dev/null
docker cp "$server:/app/ApiLiteDemo" "$work/shipped-executable"
if docker run --rm "$builder" cat /out/ApiLiteDemo | cmp - "$work/shipped-executable"; then
  docker run --rm "$builder" apk list --installed cmake openssl-dev openssl-libs-static
  pass "the package list is that of the build stage of the shipped executable"
else
  fail "the package list: a second build gave another executable than the image ships"
fi

context "$work/single"
cp "$probe/Api.cs" "$work/single/demo/"
cp "$probe/AotOpenSslProbe.csproj.template" "$work/single/demo/ApiLiteDemo.csproj"
build "$single" "$work/single"

context "$work/webhook"
cp "$repo"/demo/*.cs "$repo/demo/ApiLiteDemo.csproj" "$work/webhook/demo/"
sed -i -e 's/McpEventDelivery\.Poll, """/McpEventDelivery.Poll | McpEventDelivery.Webhook, """/' \
  -e 's/o\.Mcp\.Events = true;/o.Mcp.Events = true; o.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Webhook;/' \
  "$work/webhook/demo/Program.cs"
[ "$(grep -cF 'McpEventDelivery.Poll | McpEventDelivery.Webhook' "$work/webhook/demo/Program.cs")" -eq 2 ] ||
  { echo "run.sh: the two edits of demo/Program.cs did not both apply" >&2; exit 1; }
build "$webhook" "$work/webhook"

# start <image> [docker run arguments]: a fresh server, ready when it answers its OpenAPI document; sets $url.
start() {
  local image="$1" tries=0
  shift
  docker rm -f "$server" > /dev/null 2>&1 || true
  docker run --detach --name "$server" --no-healthcheck --publish 127.0.0.1::8080 "$@" "$image" > /dev/null
  url="http://$(docker port "$server" 8080/tcp | head -n 1)"
  until curl -sf --max-time 2 "$url/openapi.json" > /dev/null; do
    tries=$((tries + 1))
    [ "$tries" -lt 60 ] || { echo "run.sh: the server did not start" >&2; docker logs "$server" >&2; exit 1; }
    sleep 0.5
  done
}

readonly meta='"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28",'\
'"io.modelcontextprotocol/clientCapabilities":{}}'

# call <method> <params without _meta>: one MCP request of revision 2026-07-28 with the demo's token; sets $answer to
# the body, empty when no answer came.
call() {
  answer="$(curl -s --max-time 30 "$url/mcp" \
    -H 'Authorization: Bearer demo-token' -H 'Content-Type: application/json' \
    -H 'Accept: application/json, text/event-stream' -H 'MCP-Protocol-Version: 2026-07-28' \
    -H "Mcp-Method: $1" -H 'Mcp-Name: items.added' \
    --data "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"$1\",\"params\":{$2,$meta}}")" || answer=""
}

# expect <label> <text the answer holds>: the answer holds the text and the server is still running. A wrong answer
# waits for a process that is going down, so that its state and its log are read after it ended.
expect() {
  local state
  [[ $answer == *"$2"* ]] || sleep 1
  state="$(docker inspect --format '{{.State.Status}} exit={{.State.ExitCode}}' "$server")"
  if [[ $answer == *"$2"* && $state == running* ]]; then
    pass "$1: $answer"
  else
    fail "$1: answer '$answer', server $state"
    docker logs "$server" 2>&1 | tail -n 15
  fi
}

echo "--- A: the shipped demo image"
for round in 1 2 3; do
  start "$shipped"
  call events/poll '"name":"items.added","cursor":null'
  expect "A$round events/poll without a cursor" '"cursor":"'
  cursor="$(sed -n 's/.*"cursor":"\([A-Za-z0-9_-]*\)".*/\1/p' <<<"$answer")"
  if [ -n "$cursor" ]; then
    call events/poll "\"name\":\"items.added\",\"cursor\":\"$cursor\""
    expect "A$round events/poll from its cursor" '"events":[]'
  else
    fail "A$round events/poll from its cursor: NOT RUN, no cursor"
  fi
  start "$shipped"
  call events/unsubscribe '"name":"items.added","delivery":{"url":"https://receiver.invalid/hook"}'
  expect "A$round events/unsubscribe of no subscription" '"kind":"subscription"'
done
status=0
docker run --rm --no-healthcheck "$shipped" --check > "$work/check.log" 2>&1 || status=$?
tail -n 25 "$work/check.log"
if [ "$status" -eq 0 ] && grep -qx 'demo ok' "$work/check.log"; then
  pass "A the demo's --check in the image"
else
  fail "A the demo's --check in the image: exit $status"
fi

echo "--- B: one API per process"
for api in random sha256 hmac hmac-incremental fixed-time zero-memory guid add-authentication; do
  status=0
  output="$(docker run --rm --no-healthcheck "$single" "$api" 2>&1)" || status=$?
  if [ "$status" -eq 0 ] && [[ $output == *"ok $api"* ]]; then
    pass "B $api: exit 0"
  else
    fail "B $api: exit $status: $(head -n 1 <<<"$output")"
  fi
done

echo "--- C: webhook subscribe, signed and over HTTPS"
secret="whsec_$(head -c 32 /dev/urandom | base64)"
mkdir "$work/receiver" "$work/certs"
cp "$probe/Receiver.cs" "$work/receiver/"
cp "$probe/Receiver.csproj.template" "$work/receiver/Receiver.csproj"
docker network create "$network" > /dev/null
docker run --detach --name "$receiver" --network "$network" --network-alias receiver \
  -v "$work/receiver:/receiver" -v "$work/certs:/certs" -e WEBHOOK_SECRET="$secret" \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -w /receiver "$sdk" dotnet run -c Release > /dev/null
tries=0
until docker logs "$receiver" 2>&1 | grep -q 'receiver: listening'; do
  tries=$((tries + 1))
  if [ "$tries" -ge 180 ] || [ "$(docker inspect --format '{{.State.Running}}' "$receiver")" != true ]; then
    echo "run.sh: the receiver did not start" >&2
    docker logs "$receiver" >&2
    exit 1
  fi
  sleep 1
done
chmod -R a+rX "$work/certs" 2> /dev/null || true

subscribe="\"name\":\"items.added\",\"delivery\":{\"mode\":\"webhook\",\"url\":\"https://receiver:8443/hook\",\
\"secret\":\"$secret\"}"

start "$webhook" --network "$network" -v "$work/certs/ca.pem:/ca.pem:ro" -e SSL_CERT_FILE=/ca.pem
call events/subscribe "$subscribe"
expect "C events/subscribe with the CA bundle" '"id":"sub_'
if docker logs "$receiver" 2>&1 | grep -q 'receiver: signature ok'; then
  pass "C the receiver verified the HMAC signature"
else
  fail "C the receiver verified no signature"
  docker logs "$receiver" 2>&1 | tail -n 15
fi

start "$webhook" --network "$network" -v "$work/certs/ca.pem:/etc/ssl/cert.pem:ro"
call events/subscribe "$subscribe"
expect "C events/subscribe with the CA bundle at /etc/ssl/cert.pem" '"id":"sub_'

start "$webhook" --network "$network"
call events/subscribe "$subscribe"
expect "C events/subscribe without a CA bundle is refused as tls_error" '"reason":"tls_error"'

echo "--- $failures check(s) failed"
[ "$failures" -eq 0 ]
