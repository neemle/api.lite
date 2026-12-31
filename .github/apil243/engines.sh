# APIL-243, throwaway: usage engines.sh <docker image tag> [dockerd arguments...]
set -u
tag="$1"; shift
v4=com.docker.network.bridge.gateway_mode_ipv4=isolated
v6=com.docker.network.bridge.gateway_mode_ipv6=isolated
docker rm -f dind > /dev/null 2>&1
docker run -d --privileged --name dind -e DOCKER_TLS_CERTDIR= "docker:$tag-dind" dockerd -H tcp://0.0.0.0:2375 \
  -H unix:///var/run/docker.sock --tls=false "$@" > /dev/null
for _ in $(seq 1 90); do docker exec dind docker info > /dev/null 2>&1 && break; sleep 1; done
docker cp .github/apil243/probe.sh dind:/probe.sh
docker exec dind docker pull -q alpine > /dev/null
echo "ENGINE $(docker exec dind docker version --format '{{.Server.Version}}') args: $*"
for opts in "" "-o $v4" "-o $v4 -o $v6"; do
  echo "=== create --internal $opts"
  docker exec dind docker network rm n > /dev/null 2>&1
  # shellcheck disable=SC2086
  if docker exec dind docker network create --internal $opts n; then
    docker exec dind docker network inspect n --format 'ipam {{json .IPAM.Config}} ipv6={{.EnableIPv6}}'
    docker exec dind docker run --rm --network n -v /probe.sh:/probe.sh alpine sh /probe.sh
  else
    echo "RESULT create refused (exit $?)"
  fi
done
docker rm -f dind > /dev/null
