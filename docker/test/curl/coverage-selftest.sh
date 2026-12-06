#!/usr/bin/env bash
# The self-test of the coverage check (docker/test/curl/coverage.sh), part of step "self-test" of stage curl-dev. It
# builds a small clean fixture (two generated routes, one library route, one app route, one tool, fully covered), proves
# the check passes it, then plants each failure the check exists to find and requires the check to refuse it with
# its own message. A plant that is not refused, or a control that is refused, is reported; the run ends with status 1.
#
# The plants are the failures of a route, of a case, of a tool, and the ways a route could hide from the scan of the
# demo's sources and from the served OpenAPI document: another verb, a MapGroup, a call split over lines, a file in a
# subfolder, an operation whitespace hides from a text search, a tool whose properties come in another order.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
FAILS=0

# fixture <folder>: the clean demo.
fixture() {
  local d="$1" r uc
  mkdir -p "$d/suite" "$d/results" "$d/demo"
  printf '%s\n' 'R1 GET /a generated UC-001' 'R2 POST /a generated UC-002' 'R3 GET /doc library UC-007' \
    'R4 GET /own app UC-020 MapGet("/own"' > "$d/suite/routes.txt"
  printf '%s\n' 'one.tool' > "$d/suite/tools.txt"
  while read -r r uc; do
    printf '%s\tP\tPASS\t[%s.S1] positive\n%s\tN\tPASS\t[%s.S1] negative\n' "$r" "$uc" "$r" "$uc"
    printf '%s\tS\tPASS\t[SEC][%s.S1] security\n' "$r" "$uc"
  done > "$d/results/cases.tsv" <<< $'R1 UC-001\nR2 UC-002\nR3 UC-007\nR4 UC-020'
  printf '12\n' > "$d/results/cases-expected.txt"
  printf 'one.tool\tok\tP\none.tool\terror\tN\none.tool\terror\tS\n' > "$d/results/tools-hit.tsv"
  printf '%s' '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool","description":"d"}]}}' \
    > "$d/results/tools-list.json"
  printf '%s' '{"paths":{"/a":{"get":{"x":{}},"post":{"x":{}}}},"components":{"schemas":{}}}' > "$d/openapi.json"
  printf '%s\n' 'app.MapGet("/own", () => 1);' '// app.MapPost("/commented", () => 1);' > "$d/demo/Program.cs"
}

run_check() {
  bash "$here/coverage.sh" check "$1/suite" "$1/results" "$1/openapi.json" "$1/demo"
}

# plant <name> <expected message> <command...>: a fresh fixture, the command run in it; the check must refuse it (exit
# 1) with that message. The expected message "CLEAN" means the check must pass (a control).
plant() {
  local name="$1" expect="$2" dir out status=0
  shift 2
  dir="$(mktemp -d)"
  fixture "$dir"
  (cd "$dir" && "$@")
  out="$(run_check "$dir" 2>&1)" || status=$?
  rm -rf "$dir"
  if [ "$expect" = CLEAN ] && [ "$status" -eq 0 ]; then
    echo "coverage self-test: control '$name' passes"
  elif [ "$expect" != CLEAN ] && [ "$status" -eq 1 ] && grep -qF -- "$expect" <<< "$out"; then
    echo "coverage self-test: '$name' refused: $expect"
  else
    echo "coverage self-test: '$name' gave exit $status, expected '$expect': ${out:0:600}" >&2
    FAILS=$((FAILS + 1))
  fi
}

# put <file> <line>: appends a line. overwrite <file> <text>: replaces the file. drop <file> <text>: deletes the lines
# that hold the text.
put() { printf '%s\n' "$2" >> "$1"; }
overwrite() { printf '%s\n' "$2" > "$1"; }
drop() {
  grep -vF -- "$2" "$1" > "$1.new" || true
  mv "$1.new" "$1"
}
subfile() {
  mkdir -p "$(dirname "$1")"
  printf '%s\n' "$2" > "$1"
}

plant_routes() {
  plant 'control: a clean fixture' CLEAN true
  plant 'a route planted in /openapi.json' "the demo serves 'GET /planted'" \
    sed -i.bak 's#"/a":{#"/planted":{"get":{}},"/a":{#' openapi.json
  plant 'a route the demo no longer serves' "routes.txt lists 'POST /a' but /openapi.json does not serve it" \
    sed -i.bak 's#"post":{"x":{}}#"head":{"x":{}}#' openapi.json
  plant 'a route with no case at all' "R5 has no passing positive (P) case" \
    put suite/routes.txt 'R5 GET /new generated UC-001'
  plant 'A06 an operation that whitespace hides from a text search' "the demo serves 'DELETE /a'" \
    overwrite openapi.json '{ "paths" : { "/a" : { "get" : {}, "post" : {}, "delete" : {} } } }'
}

plant_sources() {
  plant 'a Map call planted in the demo code' 'the demo code calls MapGet("/planted"' \
    put demo/Program.cs 'app.MapGet("/planted", () => 1);'
  plant 'A02 an extra verb on the same path' 'the demo code calls MapPost("/own"' \
    put demo/Program.cs 'app.MapPost("/own", () => 1);'
  plant 'A02 the verb of the app route widened' 'the demo code calls MapMethods("/own"' \
    overwrite demo/Program.cs 'app.MapMethods("/own", new[] { "GET", "POST" }, () => 1);'
  plant 'A03 a route mapped through a group' 'the demo code calls MapGroup("/g"' \
    overwrite demo/Program.cs 'app.MapGroup("/g").MapGet("/own", () => 1);'
  plant 'A04 a call split over lines' 'the demo code calls MapGet("/other"' \
    overwrite demo/Program.cs $'app\n  .MapGet(\n    "/other", () => 1);'
  plant 'A04 a route in a file of a subfolder' 'the demo code calls MapGet("/hidden"' \
    subfile demo/Sub/Extra.cs 'app.MapGet("/hidden", () => 1);'
  plant 'A04 a helper that maps routes' 'the demo code calls MapHealth(' put demo/Program.cs 'app.MapHealth();'
  plant 'the app route is no longer mapped' 'does not call it' overwrite demo/Program.cs '// nothing'
  plant 'control: generated code under obj and bin is no demo code' CLEAN \
    subfile demo/obj/Gen.cs 'app.MapGet("/generated", () => 1);'
}

plant_cases() {
  plant 'a route without a security case' "R2 has no passing security (S) case" \
    drop results/cases.tsv $'R2\tS\tPASS'
  plant 'a failed case' "failed: R1 N" sed -i.bak $'s/^R1\\tN\\tPASS/R1\\tN\\tFAIL/' results/cases.tsv
  plant 'a title without a use case' "the title does not cite a use case" \
    put results/cases.tsv $'R1\tP\tPASS\tuntitled'
  plant 'a security case without [SEC]' "a security case without [SEC]" \
    put results/cases.tsv $'R1\tS\tPASS\t[UC-001.S1] x'
  plant 'cases that cite no use case of the route' "R3: no passing case cites a use case of the route" \
    sed -i.bak 's/\[UC-007/[UC-001/; s/\[SEC\]\[UC-007/[SEC][UC-001/' results/cases.tsv
  plant 'B06 a case function that logged nothing' "cases.tsv holds 12 case line(s), the suite ran 13" \
    overwrite results/cases-expected.txt 13
  plant 'B06 no count of the case functions' "cases-expected.txt is missing" rm results/cases-expected.txt
}

plant_tools() {
  plant 'a tool never refused' "the tool one.tool was never called with a refused call" drop results/tools-hit.tsv error
  plant 'a tool served and not listed' "tools/list serves 'extra.tool'" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool","description":"d"},{"name":"extra.tool"}]}}'
  plant 'A07 a tool hidden by the order of its properties' "tools/list serves 'hidden.tool'" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"description":"d","name":"one.tool"},'\
'{"description":"d","name":"hidden.tool"}]}}'
  plant 'A08 a tool with no security call' "the tool one.tool has no security ([SEC]) call" \
    drop results/tools-hit.tsv $'one.tool\terror\tS'
}

plant_routes
plant_sources
plant_cases
plant_tools
if [ "$FAILS" -gt 0 ]; then
  echo "coverage self-test: FAILED ($FAILS plant(s) not refused or control(s) refused)" >&2
  exit 1
fi
echo "coverage self-test: PASS every planted failure was refused and every control passed"
