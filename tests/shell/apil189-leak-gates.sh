#!/usr/bin/env bash
# Provenance: APIL-189, stage leak (docker/test/leak.sh, docker/test/security/leak-verdict.sh, leak-load.sh).
# The verdict of the leak profile against canned series (M8: a series that grows passes if either rule is removed, and a
# flat or noisy one must stay green, or the gate would be one that is always red), the reading of the counters against
# both spellings dotnet-counters writes, the fixed load against a fake demo (every route but the one it names is driven,
# the store is left as found, a wrong answer is counted), the profile end to end against a fake demo and a fake
# dotnet-counters (the demo is started, driven, read and stopped; a growing heap fails; a load that does not get its
# answers fails; something already on the port refuses), the tool's pin, and the stage's steps in order.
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
verdict="$security/leak-verdict.sh"
leak="$repo/docker/test/leak.sh"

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

# --- the verdict (M8: with rule 1 removed the grown series passes, with rule 2 removed the rising one passes)
expect "a flat series" 0 "PASS" bash "$verdict" verdict "$samples/series-flat.tsv"
expect "a noisy series" 0 "PASS" bash "$verdict" verdict "$samples/series-noisy.tsv"
expect "growth in percent but under 1 MiB" 0 "PASS" bash "$verdict" verdict "$samples/series-percent-only.tsv"
expect "a creep of the runtime's own buffers" 0 "PASS" bash "$verdict" verdict "$samples/series-creep.tsv"
expect "growth over 25 percent and 1 MiB" 1 "rule 1 (over 25 percent and 1048576 bytes): hit" \
  bash "$verdict" verdict "$samples/series-grown.tsv"
expect "rising at each of the last three passes by over 256 KiB" 1 "262144 bytes in all): hit" \
  bash "$verdict" verdict "$samples/series-rising.tsv"
expect "too few passes" 3 "at least 4 needed" bash "$verdict" verdict "$samples/series-short.tsv"
expect "a first pass that measured nothing" 3 "measured no heap at all" \
  bash "$verdict" verdict "$samples/series-zero.tsv"
expect "no such file" 3 "no such file" bash "$verdict" verdict "$fixture/none.tsv"
expect "no subcommand" 2 "usage" bash "$verdict"
printf '1\t1000000\n2\t1000000\n3\t1400000\n4\t1000000\n5\t1400000\n6\t1800000\n' > "$fixture/up-at-the-end.tsv"
expect "rising over the last three, not before" 1 "FAIL" bash "$verdict" verdict "$fixture/up-at-the-end.tsv"
printf '1\t1000000\n2\t1000000\n3\t1400000\n4\t1800000\n5\t1400000\n6\t1800000\n' > "$fixture/up-then-down.tsv"
expect "rising earlier, not at the end" 0 "PASS" bash "$verdict" verdict "$fixture/up-then-down.tsv"
printf '1\t1000000\n2\t1000000\n3\t1300000\n4\t1300000\n5\t1600000\n6\t1600000\n' > "$fixture/plateau.tsv"
expect "a rise by steps that stop (not strictly rising)" 0 "PASS" bash "$verdict" verdict "$fixture/plateau.tsv"

# --- the counters, in both spellings; the last row about generation 2 in the real file is its fragmentation (0), which
# is not its size
expect "event counter spelling: generation 2" 0 "gen2	5100000" \
  bash "$verdict" extract "$samples/counters-eventcounter.csv"
expect "its large object heap" 0 "loh	3000000" bash "$verdict" extract "$samples/counters-eventcounter.csv"
expect "its survivors" 0 "survivors	8107200" bash "$verdict" extract "$samples/counters-eventcounter.csv"
expect "its working set in MB" 0 "workingset	62914560" bash "$verdict" extract "$samples/counters-eventcounter.csv"
expect "metric spelling, as dotnet-counters 10 writes it: generation 2" 0 "gen2	513976" \
  bash "$verdict" extract "$samples/counters-metric.csv"
expect "its survivors" 0 "survivors	853344" bash "$verdict" extract "$samples/counters-metric.csv"
expect "no large object heap in the file" 3 "no size of generation 2 and of the large object heap" \
  bash "$verdict" extract "$samples/counters-no-loh.csv"
expect "no such csv" 3 "no such file" bash "$verdict" extract "$fixture/none.csv"

# --- a fake demo: a curl on PATH that answers like the demo, with a store of its own
mkdir -p "$fixture/bin" "$fixture/store"
export FAKE_STORE="$fixture/store" FAKE_LOG="$fixture/requests.log"
cat > "$fixture/bin/curl" << 'FAKE'
#!/usr/bin/env bash
# curl -s -o <file> -w '%{http_code}' --max-time N -X METHOD URL [-H header]... [-d body]
out="" method=GET url="" token=no body=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    -o) out="$2"; shift ;;
    -X) method="$2"; shift ;;
    -H) case "$2" in *"Bearer demo-token"*) token=yes ;; esac; shift ;;
    -d) body="$2"; shift ;;
    -s | -w | --max-time) [ "$1" = -s ] || shift ;;
    http*) url="$1" ;;
  esac
  shift
done
[ -e "$FAKE_STORE/up" ] || { printf '000'; exit 7; }
path="${url#http://127.0.0.1:5088}"
echo "$method $path" >> "$FAKE_LOG"
status=404
uuid='[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}'
id="${path##*/}"
reply='{}'
case "$method $path" in
  "POST /api/v1/items")
    if [ "${body:0:4}" = '{bad' ]; then status=400; else
      n=$(($(cat "$FAKE_STORE/n" 2> /dev/null || echo 0) + 1)); echo "$n" > "$FAKE_STORE/n"
      id="$(printf '00000000-0000-0000-0000-%012d' "$n")"; : > "$FAKE_STORE/item-$id"
      reply="{\"id\":\"$id\",\"name\":\"x\",\"quantity\":1,\"fields\":{}}"; status=200
    fi ;;
  "GET /api/v1/items" | "GET /api/v1/fields" | "GET /openapi.json" | "GET /openapi-fields.json") status=200 ;;
  "GET /api/v1/caller") status=200 ;;
  "POST /api/v1/items/inspect" | "POST /api/v1/fields") status=200 ;;
  "POST /mcp") if [ "$token" = yes ]; then status=200; else status=401; fi ;;
  "GET /api/v1/items/"* | "PUT /api/v1/items/"*) [ ! -e "$FAKE_STORE/item-$id" ] || status=200 ;;
  "DELETE /api/v1/items/"*)
    if [ "$token" != yes ] || [ "${FAKE_BREAK:-}" = delete ]; then status=401
    elif [ -e "$FAKE_STORE/item-$id" ]; then rm -f "$FAKE_STORE/item-$id"; status=200; fi ;;
esac
[ -z "$out" ] || printf '%s' "$reply" > "$out"
printf '%s' "$status"
FAKE
chmod +x "$fixture/bin/curl"
printf '#!/usr/bin/env bash\ntouch "$FAKE_STORE/up"\necho $$ > "$FAKE_STORE/pid"\nexec sleep 600\n' > \
  "$fixture/bin/dotnet"
chmod +x "$fixture/bin/dotnet"

# --- the fixed load
# shellcheck source=docker/test/security/leak-load.sh
source "$security/leak-load.sh"
export BASE=http://127.0.0.1:5088
export LEAK_BODY="$fixture/body"
touch "$FAKE_STORE/up"
: > "$FAKE_LOG"
PATH="$fixture/bin:$PATH" leak_drive 3
[ "$LEAK_MISMATCHES" -eq 0 ] || fail \
  "the load got $LEAK_MISMATCHES unexpected answers from a demo that answers as the real one"
[ "$LEAK_REQUESTS" -gt 30 ] || fail "the load made only $LEAK_REQUESTS requests in 3 iterations"
left_items() { compgen -G "$FAKE_STORE/item-*" > /dev/null; }
! left_items || fail "the load left items behind: $(ls "$FAKE_STORE")"
# every route of routes.txt is driven or named as left out, and the ones driven are the ones hit
all_routes="$(awk '$1 !~ /^#/ && NF >= 3 {print $1}' "$repo/docker/test/curl/routes.txt" | sort | tr '\n' ' ')"
# shellcheck disable=SC2086  # the two lists are words
named_routes="$(printf '%s\n' $LEAK_DRIVEN_ROUTES $LEAK_LEFT_OUT_ROUTES | sort | tr '\n' ' ')"
[ "$all_routes" = "$named_routes" ] || fail "routes.txt has '$all_routes', the load names '$named_routes'"
id_pattern='[0-9a-f-]{36}'
while read -r route method template _; do
  case "$route" in '#'* | '') continue ;; esac
  pattern="^$method ${template//\{id\}/$id_pattern}\$"
  if [[ " $LEAK_DRIVEN_ROUTES " == *" $route "* ]]; then
    grep -Eq "$pattern" "$FAKE_LOG" || fail "the load never drove $route $method $template"
  else
    ! grep -Eq "$pattern" "$FAKE_LOG" || fail "the load drove $route, which it says it leaves out"
  fi
done < "$repo/docker/test/curl/routes.txt"
LEAK_MISMATCHES=0
FAKE_BREAK=delete PATH="$fixture/bin:$PATH" leak_drive 1 2> "$fixture/mismatch.log"
[ "$LEAK_MISMATCHES" -gt 0 ] || fail "the load did not count a DELETE that answered 401"
grep -q 'DELETE .* answered 401, not 200' "$fixture/mismatch.log" || fail \
  "the mismatch is not named: $(cat "$fixture/mismatch.log")"
rm -f "$FAKE_STORE/up" "$FAKE_STORE"/item-* "$FAKE_STORE/n"

# --- the profile end to end, with a fake demo and a fake dotnet-counters
work="$fixture/work"
mkdir -p "$work/docker/test" "$work/demo/bin/Release/net10.0" "$fixture/tool/bin" "$fixture/results" "$fixture/nowhere"
cp "$leak" "$work/docker/test/leak.sh"
cp -R "$security" "$work/docker/test/security"
: > "$work/demo/bin/Release/net10.0/ApiLiteDemo.dll"
cat > "$fixture/tool/bin/dotnet-counters" << 'FAKE'
#!/usr/bin/env bash
# dotnet-counters collect --process-id P --counters System.Runtime --format csv --output PREFIX ... : the demo must be
# alive;
# the generation 2 size of the nth call is the nth number of FAKE_GEN2 (the last one repeats)
out=""
while [ "$#" -gt 0 ]; do
  [ "$1" != --output ] || out="$2"
  [ "$1" != --process-id ] || kill -0 "$2" || exit 4
  shift
done
n=$(($(cat "$FAKE_STORE/counter-calls" 2> /dev/null || echo 0) + 1)); echo "$n" > "$FAKE_STORE/counter-calls"
read -r -a series <<< "$FAKE_GEN2"
gen2="${series[$((n - 1))]:-${series[${#series[@]}-1]}}"
{
  echo 'Timestamp,Provider,Counter Name,Counter Type,Mean/Increment'
  echo "12/10/2026 02:20:26,System.Runtime,Gen 2 Size (B),Metric,$gen2"
  [ "${FAKE_NO_LOH:-}" = yes ] || echo '12/10/2026 02:20:26,System.Runtime,LOH Size (B),Metric,1000000'
} > "$out.csv"
FAKE
chmod +x "$fixture/tool/bin/dotnet-counters"
run_profile() {
  rm -f "$FAKE_STORE"/counter-calls "$FAKE_STORE/up" "$FAKE_STORE/pid" "$FAKE_STORE/n" "$FAKE_STORE"/item-*
  PATH="$fixture/bin:$PATH" LEAK_PASSES=5 LEAK_ITERATIONS=2 LEAK_IDLE_SECONDS=0 \
    bash "$work/docker/test/leak.sh" profile "$fixture/tool" "$fixture/results"
}
export FAKE_GEN2="10000000 10000000 10000000 10000000 10000000"
expect "profile of a flat heap" 0 "leak-verdict: PASS" run_profile
[ "$(wc -l < "$fixture/results/leak-series.tsv" | tr -d ' ')" = 5 ] || fail \
  "the series has not 5 passes: $(cat "$fixture/results/leak-series.tsv")"
[ "$(cat "$FAKE_STORE/counter-calls")" = 5 ] || fail "dotnet-counters was not run once per pass"
[ -s "$fixture/results/leak-verdict.txt" ] || fail "no verdict file"
! left_items || fail "the profile left items in the demo"
! kill -0 "$(cat "$FAKE_STORE/pid")" 2> /dev/null || fail "the demo is still running after the profile"
FAKE_GEN2="10000000 10000000 10000000 30000000 40000000" expect "profile of a growing heap" 1 \
  "FAIL: the managed heap grows" run_profile
! kill -0 "$(cat "$FAKE_STORE/pid")" 2> /dev/null || fail "the demo is still running after a failed profile"
FAKE_BREAK=delete expect "profile with a load that is refused" 1 "the load did not get the answers it expects" \
  run_profile
! kill -0 "$(cat "$FAKE_STORE/pid")" 2> /dev/null || fail "the demo is still running after a failed load"
FAKE_NO_LOH=yes expect "profile with counters that lack the large object heap" 3 \
  "no size of generation 2 and of the large object heap" \
  run_profile
touch "$FAKE_STORE/up"
expect "something already answers on the port" 3 "something already answers" \
  env PATH="$fixture/bin:$PATH" LEAK_PASSES=5 bash "$work/docker/test/leak.sh" profile "$fixture/tool" \
    "$fixture/results"
rm -f "$FAKE_STORE/up"
printf '#!/usr/bin/env bash\nexit 1\n' > "$fixture/bin/dotnet-exits"
mv "$fixture/bin/dotnet" "$fixture/bin/dotnet-ok"
printf '#!/usr/bin/env bash\nexit 1\n' > "$fixture/bin/dotnet"
chmod +x "$fixture/bin/dotnet"
expect "a demo that exits at once" 3 "the demo exited before it answered" run_profile
mv "$fixture/bin/dotnet-ok" "$fixture/bin/dotnet"
mv "$work/demo/bin/Release/net10.0/ApiLiteDemo.dll" "$fixture/ApiLiteDemo.dll"
expect "no demo built" 3 "the demo is not built" \
  env PATH="$fixture/bin:$PATH" bash "$work/docker/test/leak.sh" profile "$fixture/tool" "$fixture/nowhere"
mv "$fixture/ApiLiteDemo.dll" "$work/demo/bin/Release/net10.0/ApiLiteDemo.dll"
rm -rf "$fixture/tool2"
mkdir -p "$fixture/tool2"
expect "no tool installed" 3 "no dotnet-counters" bash "$work/docker/test/leak.sh" profile "$fixture/tool2" \
  "$fixture/results"

# --- the pin (M4: one changed character of the hash, or of the file)
abc_sha512='3a81oZNherrMQXNJriBBMRLm+k6JqX6iCp7u5ktV05ohkpkqJ0/BqDa6PCOj/uu9RU1EI2Q86A4qmslPpUyknw=='
printf 'abc' > "$fixture/right.nupkg"
printf 'abd' > "$fixture/wrong.nupkg"
expect "right file" 0 "match the pins" bash "$leak" verify "$fixture/right.nupkg" "$abc_sha512" 3
expect "one character of the hash changed" 3 "SHA512" bash "$leak" verify "$fixture/right.nupkg" \
  "${abc_sha512/3a81/3a82}" 3
expect "a file of the same size, other bytes" 3 "SHA512" bash "$leak" verify "$fixture/wrong.nupkg" "$abc_sha512" 3
expect "wrong size" 3 "size" bash "$leak" verify "$fixture/right.nupkg" "$abc_sha512" 4
expect "no such file" 3 "no such file" bash "$leak" verify "$fixture/none.nupkg" "$abc_sha512" 3
expect "no subcommand" 2 "usage" bash "$leak"
mkdir -p "$fixture/feeddir"
expect "fetch of a wrong file" 3 "refused" env LEAK_NUPKG_URL="file://$fixture/wrong.nupkg" bash "$leak" fetch \
  "$fixture/feeddir"
[ -z "$(ls -A "$fixture/feeddir/feed")" ] || fail "fetch of a wrong file left files behind"
printf 'abd' > "$fixture/feeddir/feed/dotnet-counters.10.0.750501.nupkg"
dotnet() { echo "dotnet $*" >> "$fixture/dotnet-calls"; }
export -f dotnet
expect "install of a wrong file" 3 "refused" bash "$leak" install "$fixture/feeddir"
[ ! -e "$fixture/dotnet-calls" ] || fail "install of a wrong file started dotnet: $(cat "$fixture/dotnet-calls")"
unset -f dotnet

# --- stage.sh: the steps of the stage in order, each stopping the stage when it fails
stagedir="$fixture/stage"
mkdir -p "$stagedir/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$stagedir/docker/test/"
printf '#!/usr/bin/env bash\necho "leak.sh $1" >> "$STAGE_CALLS"\n[ "$1" != "${STAGE_FAIL:-none}" ] || exit 7\n' \
  > "$stagedir/docker/test/leak.sh"
export STAGE_CALLS="$fixture/stage-calls"
dotnet() { echo "dotnet $*" >> "$STAGE_CALLS"; }
export -f dotnet
bash "$stagedir/docker/test/stage.sh" prepare leak > /dev/null 2>&1 || fail "prepare leak failed"
: > "$STAGE_CALLS"
expect "stage leak" 0 "leak: PASS" bash "$stagedir/docker/test/stage.sh" run leak
want="$(printf '%s\n' 'dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1' \
  'dotnet build demo -c Release' 'leak.sh fetch' 'leak.sh install' 'leak.sh profile')"
[ "$(cat "$STAGE_CALLS")" = "$want" ] || fail "stage leak ran: $(cat "$STAGE_CALLS")"
for failing in fetch install profile; do
  : > "$STAGE_CALLS"
  STAGE_FAIL="$failing" expect "stage leak, $failing fails" 7 "$failing: FAILED" bash \
    "$stagedir/docker/test/stage.sh" run leak
done
dotnet() { echo 10.0.0; }
expect "sdk of the stage" 0 "10.0.0" bash "$stagedir/docker/test/stage.sh" sdk leak
unset -f dotnet

# --- an output folder that is a symbolic link is refused: stage.sh writes nothing through it (the invariant of
# apil13-stage-boundary.sh, for the folder of this stage)
linked="$fixture/linked-leak"
mkdir -p "$linked/docker/test" "$linked/.dev-temp/test-results" "$fixture/outside-leak"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$linked/docker/test/"
ln -s "$fixture/outside-leak" "$linked/.dev-temp/test-results/leak"
expect "log into a linked leak results folder" 2 "is a symbolic link" \
  bash "$linked/docker/test/stage.sh" log leak probe < /dev/null
expect "prepare of a linked leak results folder" 2 "is a symbolic link" bash "$linked/docker/test/stage.sh" prepare leak
[ -z "$(ls -A "$fixture/outside-leak")" ] || fail "something was written through the linked leak folder"

[ "$failures" -eq 0 ]
echo "PASS apil189-leak-gates: the leak verdict refuses growth and passes a flat heap, and the profile runs end to end"
