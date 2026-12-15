#!/usr/bin/env bash
# APIL-151: runs the image publish.sh built and calls it with requests.sh, from a throwaway SDK container on its
# network. Fails at a wrong answer, a stopped server or a type initializer exception in its log.
# usage: tests/AotPatternProbe/smoke.sh <image tag>
set -euo pipefail

[ "$#" -eq 1 ] || { echo "usage: smoke.sh <image tag>" >&2; exit 2; }
probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly probe image="$1" name="apilite-aot-pattern-probe-$$" client="mcr.microsoft.com/dotnet/sdk:10.0"
readonly rows="matching default-text custom-text value-of-1000 value-of-1001"

scratch="$(mktemp -d)"
readonly scratch cidfile="$scratch/probe.cid"
trap '[ ! -s "$cidfile" ] || docker rm -f "$(cat "$cidfile")" > /dev/null 2>&1 || true
  rm -f "$cidfile" && rmdir "$scratch"' EXIT
docker run --detach --cidfile "$cidfile" --pull never --no-healthcheck --name "$name" "$image" > /dev/null

status=0
report="$(docker run --rm -i --network "container:$name" "$client" bash -s < "$probe/requests.sh")" || status=1
echo "$report"
for row in $rows; do
  grep -qE "^ok \[SEC\]\[UC-025\] $row: " <<<"$report" || { echo "smoke.sh: row $row did not report ok"; status=1; }
done

logs="$(docker logs "$name" 2>&1)"
broken="$(grep -cE 'TypeInitialization|^(fail|crit):|Unhandled' <<<"$logs" || true)"
running="$(docker inspect --format '{{.State.Running}}' "$name")"
echo "server running: $running, type initializer or unhandled error lines in its log: $broken"
if [ "$running" != true ] || [ "$broken" -ne 0 ]; then
  head -n 60 <<<"$logs"
  status=1
fi
echo "smoke.sh: exit $status"
exit "$status"
