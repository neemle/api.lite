#!/usr/bin/env bash
# The demo image of docker/demo/Dockerfile, unedited, built with marked actions and a probe route that serves the
# generated operation calls, published with NativeAOT, run and compared with REST.
set -euo pipefail
repo="$(pwd)"
work="$(mktemp -d)"
context="$work/context"
bash "$repo/.github/qa237/prepare.sh" "$repo" "$context" yes
status=0
docker build --progress=plain -f "$repo/docker/demo/Dockerfile" -t qa237-demo:local "$context" > "$work/publish.log" 2>&1 \
  || status=$?
cat "$work/publish.log"
il="$(grep -cE 'IL[23][0-9]{3}' "$work/publish.log" || true)"
echo "qa237: docker build exit $status, IL2xxx/IL3xxx lines: $il"
[ "$status" -eq 0 ] && [ "$il" -eq 0 ]
bash "$repo/tests/AotValidationProbe/warnings.sh" "$work/publish.log"
echo "qa237: no publish warning"
docker run --detach --name qa237 --no-healthcheck qa237-demo:local > /dev/null
result=0
docker run --rm -i --network container:qa237 mcr.microsoft.com/dotnet/sdk:10.0 bash -s \
  < "$repo/.github/qa237/requests.sh" || result=$?
docker logs qa237 2>&1 | tail -n 40
echo "qa237: running=$(docker inspect --format '{{.State.Running}}' qa237) requests exit $result"
exit "$result"
