#!/usr/bin/env bash
# APIL-151: runs the image publish.sh built and calls it with requests.sh, from a throwaway SDK container on its
# network. Fails at a wrong answer, a stopped server or a type initializer exception in its log.
# usage: tests/AotPatternProbe/smoke.sh <image tag>
set -euo pipefail
unset CDPATH

if [ "$#" -ne 1 ] || [[ ! $1 =~ ^apilite-[a-z0-9._-]+:[A-Za-z0-9_][A-Za-z0-9._-]*$ ]]; then
  echo "usage: smoke.sh <image tag apilite-<name>:<tag>>" >&2
  exit 2
fi
probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly probe image="$1" name="apilite-aot-pattern-probe-$$" client="mcr.microsoft.com/dotnet/sdk:10.0"
readonly rows="matching default-text custom-text value-of-1000 value-of-1001"

scratch="$(mktemp -d)"
readonly scratch cidfile="$scratch/probe.cid"
remove_probe() {
  [ -s "$cidfile" ] || return 0
  docker rm -f "$(cat "$cidfile")" > /dev/null ||
    { echo "smoke.sh: cannot remove the probe container $(cat "$cidfile")" >&2; return 1; }
  rm -f "$cidfile"
}
trap 'remove_probe || exit 1; rm -f "$cidfile"; rmdir "$scratch"' EXIT
docker run --detach --cidfile "$cidfile" --pull never --no-healthcheck --name "$name" "$image" > /dev/null

status=0
report="$(docker run --rm -i --network "container:$name" "$client" bash -s < "$probe/requests.sh")" || status=1
echo "$report"
for row in $rows; do
  grep -qE "^ok \[SEC\]\[UC-025\] $row: " <<<"$report" || { echo "smoke.sh: row $row did not report ok"; status=1; }
done
grep -qxF 'requests.sh: 0 failed' <<<"$report" ||
  { echo "smoke.sh: requests.sh did not finish without a failure"; status=1; }

logs="$(docker logs "$name" 2>&1)"
broken="$(grep -cE 'TypeInitialization|^(fail|crit):|Unhandled' <<<"$logs" || true)"
running="$(docker inspect --format '{{.State.Running}}' "$name")"
echo "server running: $running, type initializer or unhandled error lines in its log: $broken"
if [ "$running" != true ] || [ "$broken" != 0 ]; then
  head -n 60 <<<"$logs"
  status=1
fi
remove_probe || status=1
echo "smoke.sh: exit $status"
exit "$status"
