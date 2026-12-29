#!/usr/bin/env bash
# APIL-224, probe bench (probe, never merge): publishes the server of one probe, starts it in its container and calls it
# from client containers on the same network. usage: probes/bench.sh <probe folder name>
#
# Adding a probe is adding one folder probes/<name>/ (lower case, digits and dashes) with
#   server/Server.csproj  a web project that needs nothing outside server/. probes/server.Dockerfile publishes it as a
#                         static musl NativeAOT binary; it listens on 8080 unless its own code says otherwise.
#                         It counts as started only once its log says "Now listening on" (category
#                         Microsoft.Hosting.Lifetime, level Information): do not filter that line out
#   client/Dockerfile     an image, built from its own folder, that calls the host named by SERVER_HOST, prints
#                         "PASS <case>" or "FAIL <case>" for each case and exits 0 only when every case passed.
#                         A second client is a folder client-<something>/ beside it
#   pass.txt              the cases that must pass, one "<client folder> <case>" per line; # starts a comment line
# .github/workflows/probe-bench.yml finds the folder by itself; nothing else changes.
#
# The run fails when the publish fails, the server does not start or stops, a client exits non-zero, or a case of
# pass.txt has no PASS line. Publish log, client output and server log are left in .dev-temp/probes/<name>/.
set -euo pipefail
unset CDPATH

if [ "$#" -ne 1 ] || [[ ! $1 =~ ^[a-z0-9][a-z0-9-]*$ ]]; then
  echo "usage: probes/bench.sh <probe folder name>" >&2
  exit 2
fi
readonly name="$1"
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly probe="$repo/probes/$name" out="$repo/.dev-temp/probes/$name"
readonly network="probe-$name-net" server="probe-$name-server"

die() {
  echo "bench.sh: $name: $*" >&2
  exit 1
}

# An earlier run's logs must not be uploaded as this run's.
rm -f "$out"/*.log

[ -f "$probe/server/Server.csproj" ] || die "no server/Server.csproj"
[ -f "$probe/pass.txt" ] || die "no pass.txt"
clients=()
for folder in "$probe"/client "$probe"/client-*; do
  if [ -f "$folder/Dockerfile" ]; then
    client="$(basename "$folder")"
    [[ $client =~ ^client(-[a-z0-9-]+)?$ ]] || die "bad client folder name: $client"
    clients+=("$client")
  fi
done
[ "${#clients[@]}" -gt 0 ] || die "no client/Dockerfile"

# The pass list is read before anything is built, so a bad line costs no build.
required=()
while read -r client want || [ -n "$client" ]; do
  [[ -n $client && $client != \#* ]] || continue
  [ -n "$want" ] || die "pass.txt: no case on the line of '$client'"
  [[ " ${clients[*]} " == *" $client "* ]] || die "pass.txt: no client folder '$client'"
  required+=("$client $want")
done < "$probe/pass.txt"
[ "${#required[@]}" -gt 0 ] || die "pass.txt lists no case"

mkdir -p "$out"

cleanup() {
  docker logs "$server" > "$out/server.log" 2>&1 || true
  for client in "${clients[@]}"; do
    docker rm --force "probe-$name-$client" > /dev/null 2>&1 || true
  done
  docker rm --force "$server" > /dev/null 2>&1 || true
  docker network rm "$network" > /dev/null 2>&1 || true
}

echo "== publish the server"
# APIL-228: a probe that references the library brings its own server.Dockerfile and builds from the repository root.
# It is built without the cache: its warnings are counted, and a cached layer would print none.
dockerfile="$repo/probes/server.Dockerfile" context="$probe" cache=()
if [ -f "$probe/server.Dockerfile" ]; then
  dockerfile="$probe/server.Dockerfile" context="$repo" cache=(--no-cache)
fi
docker build --progress=plain "${cache[@]}" -f "$dockerfile" -t "$server" "$context" 2>&1 |
  tee "$out/publish.log" || die "the publish failed, see publish.log"
# APIL-228, AC1: TreatWarningsAsErrors does not reach every warning of a publish (NuGet audit, the native compile), so
# they are counted here. A warning fails the run at the end; the cases still run, so one run measures both.
warned=0
if [ -f "$probe/server.Dockerfile" ]; then
  warnings="$(grep -cE 'warning [A-Z]+[0-9]+|[Ww]arning ?:|CMake [Ww]arning' "$out/publish.log" || true)"
  echo "bench.sh: $name: warning lines in publish.log: $warnings" | tee -a "$out/publish.log"
  if [ "$warnings" -ne 0 ]; then
    echo "bench.sh: $name: FAIL AC1, the publish has warnings" | tee -a "$out/publish.log" >&2
    warned=1
  fi
fi
for client in "${clients[@]}"; do
  echo "== build $client"
  docker build --progress=plain -t "probe-$name-$client" "$probe/$client" 2>&1 |
    tee "$out/$client-build.log" || die "the image of $client did not build"
done

trap cleanup EXIT
docker network create --internal "$network" > /dev/null

echo "== start the server"
docker run -d --name "$server" --network "$network" --network-alias server "$server" > /dev/null
started=
for _ in $(seq 1 60); do
  logs="$(docker logs "$server" 2>&1)"
  if [[ $logs == *"Now listening on"* ]]; then
    started=1
    break
  fi
  [ "$(docker inspect -f '{{.State.Running}}' "$server")" = true ] || break
  sleep 0.5
done
docker logs "$server" 2>&1
[ -n "$started" ] || die 'the server did not start: no "Now listening on" line in its log, shown above'

failed=$warned
for client in "${clients[@]}"; do
  echo "== call the server from $client"
  status=0
  timeout 300 docker run --name "probe-$name-$client" --network "$network" -e SERVER_HOST=server \
    "probe-$name-$client" 2>&1 | tee "$out/$client.log" || status=$?
  echo "bench.sh: $client exit code $status" | tee -a "$out/$client.log"
  [ "$status" -eq 0 ] || failed=1
done

for line in "${required[@]}"; do
  read -r client want <<< "$line"
  if ! grep -qxF "PASS $want" "$out/$client.log"; then
    echo "bench.sh: $name: no 'PASS $want' from $client" >&2
    failed=1
  fi
done

[ "$(docker inspect -f '{{.State.Running}}' "$server")" = true ] || die "the server stopped during the calls"
[ "$failed" -eq 0 ] || die "failed"
echo "bench.sh: $name: passed (${#required[@]} case(s))"
