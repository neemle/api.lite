# APIL-243, throwaway: usage engines.sh <docker image tag> [dockerd arguments...]
set -u
tag="$1"; shift
v4=com.docker.network.bridge.gateway_mode_ipv4=isolated
v6=com.docker.network.bridge.gateway_mode_ipv6=isolated
docker rm -f d > /dev/null 2>&1
docker run -d --privileged --name d -e DOCKER_TLS_CERTDIR= "docker:$tag-dind" dockerd -H tcp://0.0.0.0:2375 \
  -H unix:///var/run/docker.sock --tls=false "$@" > /dev/null
for _ in $(seq 1 90); do docker exec d docker info > /dev/null 2>&1 && break; sleep 1; done
docker cp .github/apil243/probe.sh d:/probe.sh
docker exec d docker pull -q alpine > /dev/null
echo "ENGINE $(docker exec d docker version --format '{{.Server.Version}}') args: $*"
for opts in "" "-o $v4" "-o $v4 -o $v6"; do
  echo "=== create --internal $opts"
  docker exec d docker network rm n > /dev/null 2>&1
  # shellcheck disable=SC2086
  if docker exec d docker network create --internal $opts n; then
    docker exec d docker network inspect n --format 'ipam {{json .IPAM.Config}} ipv6={{.EnableIPv6}}'
    docker exec d docker run --rm --network n -v /probe.sh:/probe.sh alpine sh /probe.sh
  else
    echo "RESULT create refused (exit $?)"
  fi
done
docker rm -f d > /dev/null
