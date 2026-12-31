#!/usr/bin/env bash
# QA proof for APIL-243, throwaway: what a stock client can reach, through the step's own code. Never merged.
set -uo pipefail

docker version --format 'QA engine {{.Server.Version}}'
work="$RUNNER_TEMP/reach"
mkdir -p "$work/serve" "$work/repo/docker/test/clients/reach"
dir="$work/repo/docker/test/clients/reach"
cat > "$dir/client.sh" <<'CLIENT'
ip route
net="$(ip route | awk '!/default/ {print $1; exit}')"
base="${net%/*}"
gw="${base%.*}.1"
failed=0
pass() { echo "PASS $1"; }
fail() { echo "FAIL $*"; failed=1; }
if wget -q -T 5 -O - "http://$gw:18099/marker"; then
  fail docker-host "a listener of the Docker host answered"
else
  pass docker-host
fi
if nslookup example.com > /dev/null 2>&1; then fail external-dns "an external name resolved"; else pass external-dns; fi
if wget -q -T 5 -O /dev/null http://1.1.1.1/; then fail external-address "answered"; else pass external-address; fi
if wget -q -T 10 -O - "http://$SERVER_HOST:8080/"; then echo; pass demo; else fail demo "no answer"; fi
echo "log: mounts $(awk '{print $5}' /proc/self/mountinfo | grep -vE '^/(proc|sys|dev)' | tr '\n' ' ')"
echo "log: addresses $(ip -o addr show | awk '{print $2":"$4}' | tr '\n' ' ')"
exit "$failed"
CLIENT
printf 'FROM alpine:3\nCOPY client.sh /client.sh\nENTRYPOINT ["/bin/sh", "/client.sh"]\n' > "$dir/Dockerfile"
printf 'docker-host\nexternal-dns\nexternal-address\ndemo\n' > "$dir/pass.txt"

echo host-marker > "$work/serve/marker"
python3 -m http.server 18099 --bind 0.0.0.0 --directory "$work/serve" > "$work/listener.log" 2>&1 &
listener=$!
sleep 1

run_step() { # run_step <label> <prod-target.sh>: the step's own code, with a stand-in demo and the log on the console
  echo "===== QA $1"
  docker run -d --name qa-demo alpine:3 \
    sh -c 'while true; do printf "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok" | nc -l -p 8080; done' > /dev/null
  (
    set -euo pipefail
    repo="$work/repo"
    image=apilite-test:qareach
    log_to() { cat; }
    remove_prod_container() { :; }
    source "$2"
    target_container=qa-demo
    run_stock_clients
  ) 2>&1 | grep -E '^(PASS|FAIL|log:)|stock-client|^run\.sh|scope link|^default|^host-marker'
  docker network inspect apilite-clients-qareach --format \
    'QA network internal={{.Internal}} options={{.Options}} ipam={{range .IPAM.Config}}{{.Gateway}}{{end}}'
  docker rm -f qa-demo > /dev/null
  docker network rm apilite-clients-qareach > /dev/null
}

run_step "the step as it is" "$PWD/docker/test/prod-target.sh"
sed 's/network create --internal /&-o com.docker.network.bridge.gateway_mode_ipv4=isolated /' \
  docker/test/prod-target.sh > "$work/isolated.sh"
grep -c 'gateway_mode_ipv4=isolated' "$work/isolated.sh"
run_step "with an isolated gateway" "$work/isolated.sh"
echo "===== QA host listener"
cat "$work/listener.log"
kill "$listener"
