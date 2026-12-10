#!/usr/bin/env bash
# Provenance: APIL-189, stage dast (docker/test/dast.sh, docker/test/security/zap-gate.sh).
# The gate over ZAP reports against canned input, the refusal of any target but the stage's own demo, and the calls
# run.sh makes for the stage against a fake docker: an alert of risk High fails (M6); a scan that took fewer URLs than
# the
# routes the demo declares, or whose log names no URL count, fails (M5); ZAP is never started for another address or
# another container (M7); the demo starts and is healthy before ZAP runs, ZAP runs once for the API definition and once
# for the MCP route from the image pinned by digest on the demo's network, the demo is removed before the gate runs,
# and a ZAP that does not run to the end fails the stage without the gate.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
security="$repo/docker/test/security"
samples="$security/samples"
gate="$security/zap-gate.sh"
dast="$repo/docker/test/dast.sh"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# expect <label> <exit status wanted> <text the output must hold, or empty> <command...>
expect() {
  local label="$1" want="$2" text="$3" status=0
  shift 3
  "$@" > "$fixture/out.log" 2>&1 || status=$?
  [ "$status" -eq "$want" ] || fail "$label: exit $status, not $want: $(cat "$fixture/out.log")"
  if [ -n "$text" ]; then
    grep -qF -- "$text" "$fixture/out.log" || fail "$label: output lacks '$text': $(cat "$fixture/out.log")"
  fi
}

# --- the report gate (M6: with the floor removed the High sample passes; M5: with the URL floor removed the short one)
expect "a report with Low and Informational alerts" 0 "0 High" bash "$gate" gate "$samples/zap-clean.json" \
  "$samples/zap-12-urls.log" 4
expect "a report with no alert" 0 "0 alert(s)" bash "$gate" gate "$samples/zap-none.json" "$samples/zap-12-urls.log" 4
expect "a High alert" 1 "an alert is at the severity floor (High)" \
  bash "$gate" gate "$samples/zap-high.json" "$samples/zap-12-urls.log" 4
expect "fewer URLs than the routes" 1 "ZAP took 3 URLs" bash "$gate" gate "$samples/zap-clean.json" \
  "$samples/zap-3-urls.log" 4
expect "exactly the URLs required" 0 "(at least 3 required)" bash "$gate" gate "$samples/zap-clean.json" \
  "$samples/zap-3-urls.log" 3
expect "a log with no URL count" 3 "no line 'Total of N URLs'" \
  bash "$gate" gate "$samples/zap-clean.json" "$samples/zap-no-urls.log" 4
expect "a report with no scanned site" 3 "names no scanned site" \
  bash "$gate" gate "$samples/zap-nosite.json" "$samples/zap-12-urls.log" 4
expect "a report that does not exist" 3 "no such file" bash "$gate" gate "$fixture/none.json" \
  "$samples/zap-12-urls.log" 4
printf '{"site":[{"@name":"x","alerts":[' > "$fixture/cut.json"
expect "a truncated report" 3 "unreadable" bash "$gate" gate "$fixture/cut.json" "$samples/zap-12-urls.log" 4
expect "a least that is not a number" 2 "usage" bash "$gate" gate "$samples/zap-clean.json" \
  "$samples/zap-12-urls.log" many
expect "no subcommand" 2 "usage" bash "$gate"
expect "the tool and its version" 0 "version	2.17.0" bash "$gate" info "$samples/zap-clean.json"

# --- the target (M7)
for url in http://127.0.0.1:8080 http://127.0.0.1:8080/openapi.json; do
  expect "target $url" 0 "" bash "$dast" check-target "$url" apilite-curl-prod-ebc66beadb72
done
for url in http://127.0.0.1:8081 http://localhost:8080 http://127.0.0.1:8080.example.com http://203.0.113.5:8080 \
  https://127.0.0.1:8080 http://127.0.0.1 ''; do
  expect "target '$url'" 3 "is not the demo's own loopback address" bash "$dast" check-target "$url" \
    apilite-curl-prod-local
done
expect "the CI ident" 0 "" bash "$dast" check-target http://127.0.0.1:8080 apilite-curl-prod-local
for name in apilite-test:local apilite-curl-prod- apilite-curl-prod-A/b other apilite-prod-ebc66beadb72 ''; do
  expect "container '$name'" 3 "is not the one of this stage" bash "$dast" check-target http://127.0.0.1:8080 "$name"
done

# --- the stage against a fake docker
worktree="$fixture/worktree"
mkdir -p "$worktree/docker/test/curl" "$worktree/docker/demo" "$worktree/demo" "$fixture/bin" "$fixture/tree/app"
cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$repo/docker/test/prod-target.sh" "$dast" \
  "$worktree/docker/test/"
cp "$repo/docker/test/curl/routes.txt" "$worktree/docker/test/curl/"
cp -R "$security" "$worktree/docker/test/security"
cp "$repo/demo/Auth.cs" "$worktree/demo/Auth.cs"
: > "$worktree/docker-compose.yml"
: > "$worktree/docker/demo/Dockerfile"
: > "$fixture/tree/app/ApiLiteDemo"
tar -cf "$fixture/good.tar" -C "$fixture/tree" app
# the folder the fake "prepare" would have made
mkdir -p "$worktree/.dev-temp/test-results/dast"
export DAST_RECORD="$fixture/record" DAST_TAR="$fixture/good.tar"
cat > "$fixture/bin/docker" << 'FAKE'
#!/usr/bin/env bash
echo "$*" >> "$DAST_RECORD"
case "$*" in *" -T "*) cat > /dev/null ;; esac
case "$1" in
  info) echo '["name=seccomp,profile=builtin"]' ;;
  inspect)
    case "$*" in
      *State.Running*) echo true ;;
      *Healthcheck*) printf 'CMD\n./ApiLiteDemo\n--health\n' ;;
      *) echo sha256:feed ;;
    esac
    ;;
  image)
    case "$*" in
      *Architecture*) echo linux/amd64 ;;
      *Config.User*) echo 1654 ;;
      *Entrypoint*) echo '["./ApiLiteDemo"]' ;;
      *Healthcheck*) echo '["CMD","./ApiLiteDemo","--health"]' ;;
      *.Size*) echo 20000000 ;;
    esac
    ;;
  export) cat "$DAST_TAR" ;;
  run)
    case "$*" in
      *zap-api-scan.py*" -J zap-${DAST_ZAP_FAIL:-none}.json"*) exit "${DAST_ZAP_STATUS:-3}" ;;
      *zap-api-scan.py*) exit "${DAST_ZAP_OK:-0}" ;;
    esac
    ;;
esac
exit 0
FAKE
chmod +x "$fixture/bin/docker"

run_dast() {
  : > "$DAST_RECORD"
  status=0
  env -u CI PATH="$fixture/bin:$PATH" bash "$worktree/docker/test/run.sh" dast > "$fixture/run.log" 2>&1 || status=$?
}

line_after() {
  { grep -nF -- "$2" "$DAST_RECORD" || true; } |
    awk -F : -v after="$1" '$1 > after {print $1; found = 1; exit} END {if (!found) print 0}'
}

in_order() {
  local text at last=0
  for text in "$@"; do
    at="$(line_after "$last" "$text")"
    if [ "$at" -eq 0 ]; then
      fail "'$text' is not recorded after line $last; calls:
$(cat "$DAST_RECORD")"
      return 0
    fi
    last="$at"
  done
}

ident="$(printf '%s' "$(cd "$worktree" && pwd -P)" | sha256sum | cut -c 1-12)"
container="apilite-curl-prod-$ident"
digest='ghcr.io/zaproxy/zaproxy@sha256:d0fa70b1d435b883ed66ab97f8b50a5406dc75e9fbaeef80a8884293c8f9437c'
zap="run --rm --network container:$container --env DEMO_TOKEN=demo-token"
zap+=" --mount type=bind,src=$worktree/.dev-temp/test-results/dast,dst=/zap/wrk"

run_dast
[ "$status" -eq 0 ] || fail "dast: exit $status: $(tail -n 5 "$fixture/run.log")"
in_order "stage.sh prepare dast" "run --detach --name $container" "exec $container ./ApiLiteDemo --health" \
  "$zap" "-J zap-mcp.json" "rm -f $container" "stage.sh run dast"
grep -qF -- "-J zap-api.json" "$DAST_RECORD" || fail "no ZAP run wrote zap-api.json"
in_order "stage.sh log dast image-info" "exec $container ./ApiLiteDemo --health" "stage.sh log dast zap-api" \
  "stage.sh log dast zap-mcp"
grep -F "zap-api-scan.py" "$DAST_RECORD" | while read -r call; do
  case "$call" in
    *"$digest zap-api-scan.py "*) ;;
    *) echo "a ZAP call that is not the pinned image: $call" >&2; exit 1 ;;
  esac
done || fail "ZAP was not run from the image pinned by digest"
grep -qF -- "-t http://127.0.0.1:8080/openapi.json -f openapi" "$DAST_RECORD" || fail \
  "ZAP did not take the served definition"
grep -qF -- "-t /zap/hook/mcp-openapi.json -f openapi" "$DAST_RECORD" || fail "ZAP did not take the MCP definition"
[ "$(grep -c 'zap-api-scan.py' "$DAST_RECORD")" = 2 ] || fail "ZAP did not run exactly twice: $(cat "$DAST_RECORD")"
if grep -F "zap-api-scan.py" "$DAST_RECORD" | grep -qv -- "--network container:$container "; then
  fail "ZAP ran on a network that is not the demo's container"
fi
# the hook that gives every request the demo's token is wired: each ZAP call loads it from the folder mounted at
# /zap/hook and carries the token in its environment, and the hook itself adds an Authorization replacer from that
# variable (a scan without it would test the 401 wall and nothing behind it, with every gate green)
if grep -F "zap-api-scan.py" "$DAST_RECORD" | grep -qv -- "--hook=/zap/hook/zap-hook.py"; then
  fail "a ZAP call does not load the hook"
fi
if grep -F "zap-api-scan.py" "$DAST_RECORD" | grep -qv -- "--env DEMO_TOKEN=demo-token"; then
  fail "a ZAP call does not carry the demo's token"
fi
if grep -F "zap-api-scan.py" "$DAST_RECORD" | grep -qv -- "dst=/zap/hook,readonly"; then
  fail "a ZAP call does not mount the hook's folder at /zap/hook"
fi
hook="$security/zap-hook.py"
for text in "def zap_started(zap, target):" "zap.replacer.add_rule(" "enabled='true'" "matchtype='REQ_HEADER'" \
  "matchstring='Authorization'" "replacement='Bearer ' + os.environ['DEMO_TOKEN']"; do
  grep -qF -- "$text" "$hook" || fail "zap-hook.py lacks '$text'"
done

# ZAP's own status 2 (it raised warnings) is a scan that ran; status 3 is not, and the gate does not run after it
DAST_ZAP_OK=2 run_dast
[ "$status" -eq 0 ] || fail "dast with ZAP at status 2: exit $status: $(tail -n 5 "$fixture/run.log")"
DAST_ZAP_FAIL=mcp DAST_ZAP_STATUS=3 run_dast
[ "$status" -eq 1 ] || fail "dast with ZAP at status 3: exit $status, not 1"
grep -qF "stage.sh run dast" "$DAST_RECORD" && fail "the gate ran after ZAP failed"
[ "$(tail -n 1 "$DAST_RECORD")" = "rm -f $container" ] || fail "the demo was left running"
DAST_ZAP_FAIL=api DAST_ZAP_STATUS=1 run_dast
[ "$status" -eq 0 ] || fail "dast with the API scan at status 1 (alerts): exit $status"

# the target is refused before ZAP starts (M7), and a demo whose token moved is refused
: > "$DAST_RECORD"
expect "a base url that is not the demo's" 3 "is not the demo's own loopback address" \
  env PATH="$fixture/bin:$PATH" DAST_BASE_URL=http://203.0.113.5:8080 bash "$worktree/docker/test/dast.sh" attack \
    api "$container" "$fixture"
grep -q 'zap-api-scan' "$DAST_RECORD" && fail "ZAP was started for a target that is not the stage's own"
expect "a container that is not the stage's" 3 "is not the one of this stage" \
  env PATH="$fixture/bin:$PATH" bash "$worktree/docker/test/dast.sh" attack api other-container "$fixture"
grep -q 'zap-api-scan' "$DAST_RECORD" && fail "ZAP was started for another container"
sed -i 's/Token = "demo-token"/Token = "moved-token"/' "$worktree/demo/Auth.cs"
expect "a demo whose token moved" 3 "no longer holds the token" \
  env PATH="$fixture/bin:$PATH" bash "$worktree/docker/test/dast.sh" attack api "$container" "$fixture"
cp "$repo/demo/Auth.cs" "$worktree/demo/Auth.cs"

# --- the gate of the stage: the floor of URLs for the served definition is the number of path templates the demo
# declares
routes="$repo/docker/test/curl/routes.txt"
floor="$(awk '$1 !~ /^#/ && $4 == "generated" {print $3}' "$routes" | sort -u | wc -l | tr -d ' ')"
[ "$floor" -ge 3 ] || fail "routes.txt gives a floor of $floor"
results="$fixture/results"
mkdir -p "$results"
make_results() {
  cp "$samples/zap-clean.json" "$results/zap-api.json"
  cp "$samples/zap-clean.json" "$results/zap-mcp.json"
  printf 'Total of %s URLs\n' "$1" > "$results/zap-api.log"
  printf 'Total of 1 URLs\n' > "$results/zap-mcp.log"
}
make_results "$floor"
expect "gate with exactly the floor" 0 "ZAP took $floor URLs" bash "$dast" gate "$results"
for text in "tool: OWASP ZAP, image $digest" "report api: tool	ZAP" "report mcp: version	2.17.0" "severity mapping" \
  "results api: 1	10021"; do
  grep -qF -- "$text" "$results/dast-evidence.txt" || fail \
    "dast-evidence.txt lacks '$text': $(cat "$results/dast-evidence.txt")"
done
rm -f "$results/dast-evidence.txt"
printf 'Total of 0 URLs\n' > "$results/zap-mcp.log"
expect "gate with the MCP definition taken as no URL" 1 "ZAP took 0 URLs" bash "$dast" gate "$results"
make_results "$((floor - 1))"
expect "gate with one URL fewer than the floor" 1 "fewer than the $floor it must" bash "$dast" gate "$results"
[ ! -e "$results/dast-evidence.txt" ] || fail "evidence was written for a failed gate"
make_results "$floor"
cp "$samples/zap-high.json" "$results/zap-mcp.json"
expect "gate with a High alert in the MCP report" 1 "severity floor (High)" bash "$dast" gate "$results"
rm -f "$results/zap-mcp.json"
expect "gate with no MCP report" 3 "no such file" bash "$dast" gate "$results"

# --- stage.sh: prepare makes the folder ZAP can write, and the stage runs the gate
stage="$fixture/stage"
mkdir -p "$stage/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$stage/docker/test/"
printf '#!/usr/bin/env bash\necho "dast.sh $*" >> "$STAGE_CALLS"\n' > "$stage/docker/test/dast.sh"
export STAGE_CALLS="$fixture/stage-calls"
bash "$stage/docker/test/stage.sh" prepare dast > /dev/null 2>&1 || fail "prepare dast failed"
[ "$(stat -c %a "$stage/.dev-temp/test-results/dast")" = 777 ] || fail \
  "the dast results folder is not writable by ZAP's user"
bash "$stage/docker/test/stage.sh" prepare unit > /dev/null 2>&1 || fail "prepare unit failed"
[ "$(stat -c %a "$stage/.dev-temp/test-results/unit")" != 777 ] || fail \
  "another stage's results folder is world-writable"
: > "$STAGE_CALLS"
expect "stage dast" 0 "dast: PASS" bash "$stage/docker/test/stage.sh" run dast
grep -q "^dast.sh gate $stage/.dev-temp/test-results/dast\$" "$STAGE_CALLS" || fail \
  "stage dast ran: $(cat "$STAGE_CALLS")"

# --- an output folder that is a symbolic link is refused: stage.sh writes nothing through it (the invariant of
# apil13-stage-boundary.sh, for the folder of this stage)
linked="$fixture/linked-dast"
mkdir -p "$linked/docker/test" "$linked/.dev-temp/test-results" "$fixture/outside-dast"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$linked/docker/test/"
ln -s "$fixture/outside-dast" "$linked/.dev-temp/test-results/dast"
expect "log into a linked dast results folder" 2 "is a symbolic link" \
  bash "$linked/docker/test/stage.sh" log dast probe < /dev/null
expect "prepare of a linked dast results folder" 2 "is a symbolic link" bash "$linked/docker/test/stage.sh" prepare dast
[ -z "$(ls -A "$fixture/outside-dast")" ] || fail "something was written through the linked dast folder"

[ "$failures" -eq 0 ]
echo "PASS apil189-dast-gates: ZAP attacks only the stage's own demo; its reports are held to High and to the routes"
