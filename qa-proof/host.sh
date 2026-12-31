#!/usr/bin/env bash
# QA re-check for APIL-243, throwaway: every address the Docker host has on the clients' network, tried from a client
# started by the step's own functions. Never merged.
set -uo pipefail

docker version --format 'QA engine {{.Server.Version}}'
work="$RUNNER_TEMP/host"
dir="$work/repo/docker/test/clients/reach"
mkdir -p "$work/serve" "$dir"
printf 'FROM alpine:3\nENTRYPOINT ["sleep", "120"]\n' > "$dir/Dockerfile"
printf 'one\n' > "$dir/pass.txt"
echo host-marker > "$work/serve/marker"
python3 -m http.server 18099 --bind :: --directory "$work/serve" > "$work/listener.log" 2>&1 &
listener=$!
sleep 1

stage=docker/test/prod-target.sh
grep -c '^client_network_options=(--internal ' "$stage"
sed 's/^client_network_options=(--internal /client_network_options=(--ipv6 --internal /' "$stage" > "$work/ipv6.sh"

probe() { # probe <label> <prod-target.sh> <step|control>
  local label="$1" client=apilite-client-qareach-reach network=apilite-clients-qareach id bridge address target
  echo "===== QA $label"
  docker run -d --name qa-demo alpine:3 sleep 600 > /dev/null
  (
    set -euo pipefail
    repo="$work/repo"
    image=apilite-test:qareach
    log_to() { cat > /dev/null; }
    source "$2"
    if [ "$3" = step ]; then create_client_network "$network"; else
      docker network create --ipv6 --internal "$network" > /dev/null; fi
    docker network connect --alias demo "$network" qa-demo
    build_stock_client reach
    start_stock_client reach
  ) || echo "QA $label: could not set up"
  id="$(docker network inspect -f '{{.Id}}' "$network")"
  bridge="br-${id:0:12}"
  docker network inspect -f 'QA ipam {{json .IPAM.Config}} ipv6={{.EnableIPv6}}' "$network"
  echo "QA host addresses on the bridge: $(ip -o addr show dev "$bridge" | awk '{print $4}' | tr '\n' ' ')"
  echo "QA client addresses: $(docker exec "$client" ip -o addr show dev eth0 | awk '{print $4}' | tr '\n' ' ')"
  for address in $(ip -o addr show dev "$bridge" | awk '{print $4}' | cut -d / -f 1); do
    target="$address"
    case "$address" in fe80:*) target="$address%eth0" ;; esac
    if docker exec "$client" sh -c "printf 'GET /marker HTTP/1.0\r\n\r\n' | timeout 5 nc '$target' 18099" 2>&1 |
      grep -q host-marker; then echo "QA REACHED $address"; else echo "QA not reached $address"; fi
  done
  docker rm -f "$client" qa-demo > /dev/null
  docker network rm "$network" > /dev/null
}

probe "control: plain internal network with IPv6" "$stage" control
probe "the step as it is" "$stage" step
probe "the step on a daemon that gives networks IPv6" "$work/ipv6.sh" step
echo "===== QA host listener"
cat "$work/listener.log"
kill "$listener"
