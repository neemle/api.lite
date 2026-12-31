#!/usr/bin/env bash
# QA proof for APIL-243, throwaway: the stock-client step of stage curl-prod on a real Docker. Never merged.
set -uo pipefail

root="$PWD"
out="$RUNNER_TEMP/qa"
mkdir -p "$out/serve"
bad=0
check() { # check <label> <command...>
  local label="$1"
  shift
  if "$@" > /dev/null 2>&1; then echo "QA-OK   $label"; else echo "QA-FAIL $label"; bad=1; fi
}

docker version --format 'QA engine {{.Server.Version}} client {{.Client.Version}}'

# two real worktrees of this checkout, so the names come from two paths (CI is unset for their runs)
git worktree add --detach .git/wt/qa-a HEAD > /dev/null
git worktree add --detach .git/wt/qa-b HEAD > /dev/null
wa="$root/.git/wt/qa-a"
wb="$root/.git/wt/qa-b"

client() { # client <worktree> <name> <pass list>; the client's script on standard input
  local dir="$1/docker/test/clients/$2"
  mkdir -p "$dir"
  cat > "$dir/client.sh"
  printf 'FROM alpine:3\nCOPY client.sh /client.sh\nENTRYPOINT ["/bin/sh", "/client.sh"]\n' > "$dir/Dockerfile"
  printf '%b' "$3" > "$dir/pass.txt"
}

client "$wa" reach 'docker-host\nexternal-dns\nexternal-address\ndemo\n' <<'CLIENT'
failed=0
pass() { echo "PASS $1"; }
fail() { echo "FAIL $*"; failed=1; }
ip route
net="$(ip route | awk '!/default/ {print $1; exit}')"
base="${net%/*}"
gw="${base%.*}.1"
echo "log: host address on this network would be $gw"
if wget -q -T 5 -O - "http://$gw:18099/marker"; then
  fail docker-host "a listener of the Docker host answered on the internal network"
else
  pass docker-host
fi
if nslookup example.com > /dev/null 2>&1; then fail external-dns "an external name resolved"; else pass external-dns; fi
if wget -q -T 5 -O /dev/null http://1.1.1.1/; then fail external-address "answered"; else pass external-address; fi
if wget -q -T 10 -O /dev/null "http://$SERVER_HOST:8080/openapi.json"; then pass demo; else fail demo "no answer"; fi
echo "log: --- env"
env | sort
echo "log: --- mounts"
awk '{print $5}' /proc/self/mountinfo | grep -vE '^/(proc|sys|dev)'
exit "$failed"
CLIENT

client "$wa" crash 'one\n' <<'CLIENT'
echo "PASS one"
exit 3
CLIENT

client "$wa" hang 'early\n' <<'CLIENT'
trap '' TERM INT
echo "PASS early"
sleep 900
CLIENT

client "$wa" nobuild 'one\n' <<'CLIENT'
echo "PASS one"
CLIENT
printf 'FROM alpine:3\nRUN false\n' > "$wa/docker/test/clients/nobuild/Dockerfile"

client "$wa" nostart 'one\n' <<'CLIENT'
echo "PASS one"
CLIENT
printf 'FROM alpine:3\nENTRYPOINT ["/no/such/file"]\n' > "$wa/docker/test/clients/nostart/Dockerfile"

client "$wb" slow 'demo\n' <<'CLIENT'
sleep 20
if wget -q -T 10 -O /dev/null "http://$SERVER_HOST:8080/openapi.json"; then echo "PASS demo"; else exit 1; fi
CLIENT

echo host-marker > "$out/serve/marker"
python3 -m http.server 18099 --bind 0.0.0.0 --directory "$out/serve" > "$out/listener.log" 2>&1 &
listener=$!
docker events --filter type=container --filter type=network \
  --format '{{.TimeNano}} {{.Type}} {{.Action}} {{.Actor.Attributes.name}} {{.Actor.Attributes.container}}' \
  > "$out/events.log" 2>&1 &
events=$!

stage() { (cd "$1" && env -u CI docker/test/run.sh curl-prod > "$2" 2>&1); }

# --- AC7: worktree b runs a whole stage, cleanup included, while a client of worktree a is running
(stage "$wa" "$out/wa.log"; echo $? > "$out/wa.status") &
wa_job=$!
hang=""
for _ in $(seq 1 900); do
  hang="$(docker ps --format '{{.Names}}' | grep -E '^apilite-client-.*-hang$' | head -n 1)"
  [ -n "$hang" ] && break
  [ -e "$out/wa.status" ] && break
  sleep 1
done
echo "QA a's running client: ${hang:-none}"
stage "$wb" "$out/wb.log"
wb_status=$?
echo "QA worktree b exit $wb_status"
check "AC7 b passed while a was running" [ "$wb_status" -eq 0 ]
if [ -e "$out/wa.status" ]; then
  echo "QA note: a ended before b did; the order in the events below decides"
else
  check "AC7 a's client still runs after b's whole cleanup" \
    [ "$(docker inspect --format '{{.State.Running}}' "$hang")" = true ]
fi
wait "$wa_job"
echo "QA worktree a exit $(cat "$out/wa.status")"
check "a's stage failed with exit 1" [ "$(cat "$out/wa.status")" = 1 ]

echo "===== worktree a, client lines"
grep -E '^(PASS|FAIL|log:)|stock-client|stock client|^run\.sh|^=== stage|^[0-9]+\.[0-9]+\.|^[A-Z_]+=|^/|scope link' \
  "$out/wa.log" | grep -vE '^/bin|^#' | head -n 90
echo "===== worktree b, client lines"
grep -E '^(PASS|FAIL)|stock-client|stock client|^=== stage' "$out/wb.log"
echo "===== host listener"
cat "$out/listener.log"

check "AC1 crash: status 3 is red" grep -qF 'stock-client crash: the client ended with status 3' "$out/wa.log"
check "deadline on real docker" \
  grep -qF 'stock-client hang: the client did not end within its deadline' "$out/wa.log"
check "real build failure" grep -qF 'stock-client nobuild: its image did not build' "$out/wa.log"
check "real start failure" grep -qF 'stock-client nostart: its container did not start' "$out/wa.log"
check "b's client passed" grep -qF 'stock-client slow: passed' "$out/wb.log"

left() { { docker ps -a --format '{{.Names}}'; docker network ls --format '{{.Name}}'; } |
  grep -E '^apilite-(client|clients|curl-prod)' || true; }
echo "QA left after both runs: $(left | tr '\n' ' ')"
check "AC5 nothing left after a red and a green run" [ -z "$(left)" ]

echo "===== events (containers and networks of the stage)"
grep -E ' (create|start|kill|die|destroy|connect|disconnect) ' "$out/events.log" |
  grep -E 'apilite-(client|clients|curl-prod)' | sort -n

# --- an interrupted run: Ctrl-C while a client runs, then a killed run and the run after it
rm -rf "$wb/docker/test/clients/slow"
client "$wb" wait 'one\n' <<'CLIENT'
sleep 100
echo "PASS one"
CLIENT

# job control: each background run is a process group of its own and SIGINT is not ignored in it, as at a terminal
set -m
start_until_client() { # start_until_client <log>: a run of b in the background; sets $group
  (cd "$wb" && exec env -u CI docker/test/run.sh curl-prod > "$1" 2>&1) &
  group=$!
  for _ in $(seq 1 600); do
    docker ps --format '{{.Names}}' | grep -qE '^apilite-client-.*-wait$' && return 0
    sleep 1
  done
  return 1
}

check "interrupt: client started" start_until_client "$out/int.log"
kill -INT -- "-$group"
wait "$group"
echo "QA interrupted run exit $?"
sleep 5
echo "QA left after interrupt: $(left | tr '\n' ' ')"
check "interrupt: nothing left" [ -z "$(left)" ]

check "kill: client started" start_until_client "$out/kill.log"
kill -KILL -- "-$group"
wait "$group"
echo "QA left after kill -9: $(left | tr '\n' ' ')"
client "$wb" wait 'one\n' <<'CLIENT'
echo "PASS one"
CLIENT
stage "$wb" "$out/after.log"
after=$?
grep -E 'stock-client|^=== stage|already|rror' "$out/after.log" | tail -n 12
check "the run after a killed one passes" [ "$after" -eq 0 ]
check "and leaves nothing" [ -z "$(left)" ]

# --- the remedy for the docker-host route, if the first case found one: an internal network with no host address
docker network create --internal -o com.docker.network.bridge.gateway_mode_ipv4=isolated qa-iso > /dev/null &&
  docker run -d --name qa-iso-server --network qa-iso --network-alias demo alpine:3 \
    sh -c 'while true; do printf "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok" | nc -l -p 8080; done' > /dev/null &&
  docker run --rm --network qa-iso alpine:3 sh -c '
    ip route
    net="$(ip route | awk "{print \$1; exit}")"; base="${net%/*}"; gw="${base%.*}.1"
    if wget -q -T 5 -O - "http://$gw:18099/marker"; then echo "QA isolated: host REACHED"; else
      echo "QA isolated: host not reached at $gw"; fi
    if wget -q -T 5 -O - http://demo:8080/; then echo " QA isolated: peer reached"; else
      echo "QA isolated: peer NOT reached"; fi'
docker rm -f qa-iso-server > /dev/null 2>&1
docker network rm qa-iso > /dev/null 2>&1

# --- the configured proxy of the Docker client, all five kinds, on the real CLI
cfg="$out/dockercfg"
mkdir -p "$cfg"
url='http://qa:qa-marker-secret@proxy.invalid:3128'
printf '{"proxies":{"default":{"httpProxy":"%s","httpsProxy":"%s","ftpProxy":"%s","allProxy":"%s","noProxy":"%s"}}}' \
  "$url" "$url" "$url" "$url" qa-marker-secret.invalid > "$cfg/config.json"
client "$wb" env 'one\n' <<'CLIENT'
env | sort
CLIENT
(
  export DOCKER_CONFIG="$cfg"
  repo="$wb"
  image=apilite-test:qaproxy
  source "$wb/docker/test/prod-target.sh"
  docker network create --internal "$(client_network_name)" > /dev/null
  docker build -q -t "$(client_image_name env)" "$wb/docker/test/clients/env" > /dev/null
  start_stock_client env
  docker wait "$(client_container_name env)" > /dev/null
  docker logs "$(client_container_name env)" > "$out/env.log" 2>&1
  docker run --rm --network none alpine:3 env > "$out/env-control.log" 2>&1
  docker rm -f "$(client_container_name env)" > /dev/null
  docker network rm "$(client_network_name)" > /dev/null
)
echo "===== a client's environment under a configured proxy"
cat "$out/env.log"
check "control: Docker adds the configured proxy to a container" grep -q qa-marker-secret "$out/env-control.log"
check "the client's environment was read" grep -qx 'SERVER_HOST=demo' "$out/env.log"
if grep -q qa-marker-secret "$out/env.log"; then echo "QA-FAIL the client got the proxy"; bad=1; else
  echo "QA-OK   the client got no configured proxy"; fi

kill "$listener" "$events" 2> /dev/null
echo "QA real-docker finished, failed checks: $bad"
exit "$bad"
