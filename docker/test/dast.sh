#!/usr/bin/env bash
# Stage dast (docs/testing.md "DAST"): dynamic application security testing of the production image of the demo with
# OWASP ZAP. The target is the container docker/test/run.sh started for this stage from docker/demo/Dockerfile (the same
# target stage 6 tests); ZAP runs from an image pinned by digest, in a container of its own on that container's network,
# so it reaches the demo on the demo's own loopback and nothing else. Two halves:
#
#   dast.sh attack <api|mcp> <container> <results>   the host half (run by docker/test/run.sh, on the host's Docker):
#                                                    api = the served /openapi.json, mcp = the MCP route, which is not
#                                                    in that document (security/mcp-openapi.json); writes
#                                                    <results>/zap-<name>.json and .html; the output is the scan's log
#   dast.sh check-target <url> <container>           refuse unless the url is the demo's own loopback address and the
#                                                    container is the one run.sh named for this stage
#   dast.sh gate <results>                           the container half (run by docker/test/stage.sh): holds each
#                                                    report to
#                                                    the severity floor (High) and to the number of routes it must have
#                                                    taken, and writes dast-evidence.txt
#
# Exit status: 0 passed, 1 the gate refused, 2 usage, 3 refused (a target that is not the stage's own, ZAP failed to
# run,
# a file the gate needs is missing).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
readonly here repo
readonly security="$here/security"

# ZAP: the stable image of ghcr.io/zaproxy/zaproxy, by the digest of its multi-platform index (never by a tag, which
# moves).
readonly zap_image="ghcr.io/zaproxy/zaproxy@sha256:d0fa70b1d435b883ed66ab97f8b50a5406dc75e9fbaeef80a8884293c8f9437c"
readonly demo_port=8080
# The fixed bearer token of the demo (demo/Auth.cs); checked against that file before every scan.
readonly demo_token="demo-token"
readonly targets=(api mcp)

usage() {
  echo "usage: dast.sh <attack <api|mcp> <container> <results>|check-target <url> <container>|gate <results>>" >&2
  exit 2
}

refuse() {
  echo "dast.sh: refused: $*" >&2
  exit 3
}

# check_target <url> <container>: the one place that decides what ZAP may attack: the loopback address of the demo's
# port, from the container run.sh named for this stage (apilite-curl-prod-<ident>).
check_target() {
  case "$1" in
    "http://127.0.0.1:$demo_port" | "http://127.0.0.1:$demo_port/"*) ;;
    *) refuse "the target $1 is not the demo's own loopback address (http://127.0.0.1:$demo_port)" ;;
  esac
  case "$2" in
    apilite-curl-prod-*) ;;
    *) refuse "the container '$2' is not the one of this stage (apilite-curl-prod-<ident>)" ;;
  esac
  case "${2#apilite-curl-prod-}" in
    '' | *[!a-z0-9._-]*) refuse "the container '$2' is not the one of this stage (apilite-curl-prod-<ident>)" ;;
  esac
}

attack() {
  local name="$1" container="$2" results="$3" base target status=0
  base="${DAST_BASE_URL:-http://127.0.0.1:$demo_port}"
  check_target "$base" "$container"
  grep -q "Token = \"$demo_token\"" "$repo/demo/Auth.cs" || refuse "demo/Auth.cs no longer holds the token $demo_token"
  [ -d "$results" ] || refuse "no results folder: $results"
  case "$name" in
    api) target="$base/openapi.json" ;;
    mcp) target="/zap/hook/mcp-openapi.json" ;;
    *) usage ;;
  esac
  [ "$(docker inspect --format '{{.State.Running}}' "$container")" = true ] || refuse "$container is not running"
  echo "--- dast: ZAP $zap_image scans $target (api scan, active) on the network of $container"
  docker run --rm --network "container:$container" --env "DEMO_TOKEN=$demo_token" \
    --mount "type=bind,src=$results,dst=/zap/wrk" --mount "type=bind,src=$security,dst=/zap/hook,readonly" \
    "$zap_image" zap-api-scan.py -t "$target" -f openapi -J "zap-$name.json" -r "zap-$name.html" \
    --hook=/zap/hook/zap-hook.py -z "-silent" || status=$?
  # ZAP's own status is 1 or 2 when it raised alerts: the gate decides on the report, so 0, 1 and 2 are a scan that ran.
  case "$status" in
    0 | 1 | 2) echo "--- dast: ZAP ended with status $status (a scan that ran)" ;;
    *) refuse "ZAP did not run to the end (exit $status)" ;;
  esac
}

# least_urls <api|mcp>: the fewest URLs ZAP must have taken: for the served document, one per path template the demo's
# controllers declare (the rows of kind generated in routes.txt); for the MCP seed, its one route.
least_urls() {
  case "$1" in
    api) awk '$1 !~ /^#/ && $4 == "generated" { paths[$3] = 1 } END { n = 0; for (p in paths) n++; print n }' \
      "$here/curl/routes.txt" ;;
    *) echo 1 ;;
  esac
}

gate() {
  local results="$1" name status=0
  for name in "${targets[@]}"; do
    bash "$security/zap-gate.sh" gate "$results/zap-$name.json" "$results/zap-$name.log" "$(least_urls "$name")" \
      | tee "$results/dast-$name-results.txt" || status=$?
  done
  [ "$status" -eq 0 ] || exit "$status"
  write_evidence "$results"
}

write_evidence() {
  local results="$1" name
  {
    echo "DAST evidence (section 801.1 DAST), written by docker/test/dast.sh"
    echo "tool: OWASP ZAP, image $zap_image"
    echo "target: the production image of the demo (docker/demo/Dockerfile), started by docker/test/run.sh for this"
    echo "  stage,"
    echo "  reached on its own loopback http://127.0.0.1:$demo_port from a container on its network; no other host"
    echo "scan: zap-api-scan.py, active scan, with the demo's bearer token on every request (zap-hook.py)"
    for name in "${targets[@]}"; do
      bash "$security/zap-gate.sh" info "$results/zap-$name.json" | sed "s/^/report $name: /"
      sed 's/^/results '"$name"': /' "$results/dast-$name-results.txt"
    done
    echo "severity mapping: an alert of risk code 3 (High) fails the stage; Medium, Low and Informational are listed in"
    echo "  dast-<target>-results.txt and do not fail it"
  } > "$results/dast-evidence.txt"
}

case "${1:-}:$#" in
  attack:4) attack "$2" "$3" "$4" ;;
  check-target:3) check_target "$2" "$3" ;;
  gate:2) gate "$2" ;;
  *) usage ;;
esac
