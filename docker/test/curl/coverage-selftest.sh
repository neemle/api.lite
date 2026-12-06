#!/usr/bin/env bash
# The self-test of the coverage check (docker/test/curl/coverage.sh), part of step "self-test" of stage curl-dev. It
# builds a small clean fixture (two generated routes, one library route, one app route, one tool, fully covered), proves
# the check passes it, then plants each failure the check exists to find and requires the check to refuse it with
# its own message. A plant that is not refused, a control that is refused, a plant whose own command failed, and a plant
# that makes more problems than the one it is about are reported; the run ends with status 1.
#
# The plants are the failures of a route, of a case, of a tool, and the ways a route could hide from the scan of the
# demo's sources and from the served OpenAPI document: another verb, a MapGroup, a call split over lines, a file in a
# subfolder, an operation whitespace hides from a text search, a tool whose properties come in another order, a document
# that is not strict JSON, a // inside a string, a call made twice, a generic call, a case function that ran twice.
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
    printf '%s\tP\tPASS\t[%s.S1] positive\t%s_p\n%s\tN\tPASS\t[%s.S1] negative\t%s_n\n' "$r" "$uc" "$r" "$r" "$uc" "$r"
    printf '%s\tS\tPASS\t[SEC][%s.S1] security\t%s_s\n' "$r" "$uc" "$r"
  done > "$d/results/cases.tsv" <<< $'R1 UC-001\nR2 UC-002\nR3 UC-007\nR4 UC-020'
  awk -F'\t' '{ print $5 }' "$d/results/cases.tsv" > "$d/results/cases-expected.txt"
  printf 'one.tool\tok\tP\none.tool\terror\tN\none.tool\terror\tS\n' > "$d/results/tools-hit.tsv"
  printf '%s' '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool","description":"d"}]}}' \
    > "$d/results/tools-list.json"
  printf '%s' '{"paths":{"/a":{"get":{"x":{}},"post":{"x":{}}}},"components":{"schemas":{}}}' > "$d/openapi.json"
  printf '%s\n' 'app.MapGet("/own", () => 1);' '// app.MapPost("/commented", () => 1);' > "$d/demo/Program.cs"
}

run_check() {
  bash "$here/coverage.sh" check "$1/suite" "$1/results" "$1/openapi.json" "$1/demo"
}

# plant <name> <expected message> <command...>: a fresh fixture, the command run in it (it must succeed, or the plant
# proved nothing); the check must refuse it (exit 1) with that message. The expected message "CLEAN" means the
# check must pass (a control). With PLANT_PROBLEMS=<n> in the environment the check must report exactly n problems, so
# that the plant is refused for its own reason and no other.
plant() {
  local name="$1" expect="$2" dir out status=0 made=0 got
  shift 2
  dir="$(mktemp -d)"
  fixture "$dir"
  (cd "$dir" && "$@") > /dev/null 2>&1 || made=$?
  out="$(run_check "$dir" 2>&1)" || status=$?
  rm -rf "$dir"
  got="$(grep -oE 'FAILED \([0-9]+ problem' <<< "$out" | grep -oE '[0-9]+' || true)"
  if [ "$made" -ne 0 ]; then
    echo "coverage self-test: '$name': the command that makes the plant failed (status $made)" >&2
    FAILS=$((FAILS + 1))
  elif [ -n "${PLANT_PROBLEMS:-}" ] && [ "${got:-0}" != "$PLANT_PROBLEMS" ] && [ "$expect" != CLEAN ]; then
    echo "coverage self-test: '$name' made ${got:-0} problem(s), expected $PLANT_PROBLEMS: ${out:0:600}" >&2
    FAILS=$((FAILS + 1))
  elif [ "$expect" = CLEAN ] && [ "$status" -eq 0 ]; then
    echo "coverage self-test: control '$name' passes"
  elif [ "$expect" != CLEAN ] && [ "$status" -eq 1 ] && grep -qF -- "$expect" <<< "$out"; then
    echo "coverage self-test: '$name' refused with ${got:-?} problem(s): $expect"
  else
    echo "coverage self-test: '$name' gave exit $status, expected '$expect': ${out:0:600}" >&2
    FAILS=$((FAILS + 1))
  fi
}

# put <file> <line>: appends a line. overwrite <file> <text>: replaces the file. drop <file> <text>: deletes the lines
# that hold the text. subfile <file> <text>: a new file, folders made. replace <file> <from> <to>: one text for another.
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
replace() {
  local text
  text="$(cat "$1")"
  grep -qF -- "$2" <<< "$text" || return 1
  printf '%s\n' "${text//"$2"/$3}" > "$1"
}

plant_routes() {
  plant 'control: a clean fixture' CLEAN true
  PLANT_PROBLEMS=1 plant 'a route planted in /openapi.json' "the demo serves 'GET /planted'" \
    replace openapi.json '"/a":{' '"/planted":{"get":{}},"/a":{'
  PLANT_PROBLEMS=2 plant 'a route the demo no longer serves' \
    "routes.txt lists 'POST /a' but /openapi.json does not serve it" \
    replace openapi.json '"post":{"x":{}}' '"head":{"x":{}}'
  PLANT_PROBLEMS=5 plant 'a route with no case at all' "R5 has no passing positive (P) case" \
    put suite/routes.txt 'R5 GET /new generated UC-001'
  PLANT_PROBLEMS=1 plant 'A06 an operation that whitespace hides from a text search' "the demo serves 'DELETE /a'" \
    overwrite openapi.json '{ "paths" : { "/a" : { "get" : {}, "post" : {}, "delete" : {} } } }'
}

plant_documents() {
  PLANT_PROBLEMS=1 plant 'F10 text after the served document' "the served /openapi.json is not strict JSON" \
    overwrite openapi.json '{"paths":{"/a":{"get":{},"post":{}}}} x'
  PLANT_PROBLEMS=1 plant 'F10 a served document that is cut off' "the served /openapi.json is not strict JSON" \
    overwrite openapi.json '{"paths":{"/a":{"get":{},"post":{}}'
  PLANT_PROBLEMS=1 plant 'F10 a tools/list answer that is cut off' "the tools/list answer is not strict JSON" \
    overwrite results/tools-list.json '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"}'
  PLANT_PROBLEMS=1 plant 'F33 no served document at all' "the served /openapi.json is missing or empty" rm openapi.json
  PLANT_PROBLEMS=1 plant 'F33 an empty tools/list file' "the tools/list answer is missing or empty" \
    truncate -s 0 results/tools-list.json
  PLANT_PROBLEMS=1 plant 'F12 an operation the document names twice' \
    "the served /openapi.json names 'GET /a' more than once" \
    overwrite openapi.json '{"paths":{"/a":{"get":{},"get":{},"post":{}}}}'
}

plant_sources() {
  PLANT_PROBLEMS=1 plant 'a Map call planted in the demo code' 'the demo code calls MapGet("/planted"' \
    put demo/Program.cs 'app.MapGet("/planted", () => 1);'
  PLANT_PROBLEMS=1 plant 'A02 an extra verb on the same path' 'the demo code calls MapPost("/own"' \
    put demo/Program.cs 'app.MapPost("/own", () => 1);'
  PLANT_PROBLEMS=2 plant 'A02 the verb of the app route widened' 'the demo code calls MapMethods("/own"' \
    overwrite demo/Program.cs 'app.MapMethods("/own", new[] { "GET", "POST" }, () => 1);'
  PLANT_PROBLEMS=1 plant 'A03 a route mapped through a group' 'the demo code calls MapGroup("/g"' \
    overwrite demo/Program.cs 'app.MapGroup("/g").MapGet("/own", () => 1);'
  PLANT_PROBLEMS=2 plant 'A04 a call split over lines' 'the demo code calls MapGet("/other"' \
    overwrite demo/Program.cs $'app\n  .MapGet(\n    "/other", () => 1);'
  PLANT_PROBLEMS=1 plant 'A04 a route in a file of a subfolder' 'the demo code calls MapGet("/hidden"' \
    subfile demo/Sub/Extra.cs 'app.MapGet("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'A04 a helper that maps routes' 'the demo code calls MapHealth(' \
    put demo/Program.cs 'app.MapHealth();'
  PLANT_PROBLEMS=1 plant 'the app route is no longer mapped' 'does not call it' overwrite demo/Program.cs '// nothing'
  plant 'control: generated code under obj and bin is no demo code' CLEAN \
    subfile demo/obj/Gen.cs 'app.MapGet("/generated", () => 1);'
}

plant_scan() {
  PLANT_PROBLEMS=1 plant 'F16 a // inside a string does not hide the route after it' \
    'the demo code calls MapPost("/hidden"' \
    put demo/Program.cs 'var u = "a //b"; app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'F17 the same call twice is one call too many' \
    'the demo code calls MapGet("/own" 2 time(s), routes.txt lists 1' put demo/Program.cs 'app.MapGet("/own", () => 2);'
  PLANT_PROBLEMS=1 plant 'F19 a generic mapping call is seen' 'the demo code calls MapGrpcService<Svc>(' \
    put demo/Program.cs 'app.MapGrpcService<Svc>();'
  plant 'control: a block comment is no route' CLEAN put demo/Program.cs '/* app.MapPost("/commented2", () => 1); */'
  plant 'control: a block comment over lines is no route' CLEAN \
    put demo/Program.cs $'/*\napp.MapPost("/commented3", () => 1);\n*/'
  plant 'control: a // comment after code is no route' CLEAN \
    put demo/Program.cs 'var x = 1; // app.MapPost("/commented4", () => 1);'
}

plant_cases() {
  PLANT_PROBLEMS=2 plant 'a route without a security case' "R2 has no passing security (S) case" \
    drop results/cases.tsv $'R2\tS\tPASS'
  PLANT_PROBLEMS=2 plant 'a failed case' "failed: R1 N" replace results/cases.tsv $'R1\tN\tPASS' $'R1\tN\tFAIL'
  PLANT_PROBLEMS=2 plant 'a title without a use case' "the title does not cite a use case" \
    put results/cases.tsv $'R1\tP\tPASS\tuntitled\t'
  PLANT_PROBLEMS=2 plant 'a security case without [SEC]' "a security case without [SEC]" \
    put results/cases.tsv $'R1\tS\tPASS\t[UC-001.S1] x\t'
  PLANT_PROBLEMS=1 plant 'cases that cite no use case of the route' \
    "R3: no passing case cites a use case of the route" \
    replace results/cases.tsv '[UC-007' '[UC-001'
}

plant_functions() {
  PLANT_PROBLEMS=1 plant 'B06 a case function that logged nothing' \
    "the case function r9_never_ran was registered and logged no case" put results/cases-expected.txt r9_never_ran
  PLANT_PROBLEMS=1 plant 'B06 no list of the case functions' "cases-expected.txt is missing or empty" \
    rm results/cases-expected.txt
  PLANT_PROBLEMS=1 plant 'F01 a case function that ran twice' "the case function R1_p logged more than one case" \
    put results/cases.tsv $'R1\tP\tPASS\t[UC-001.S1] again\tR1_p'
  PLANT_PROBLEMS=1 plant 'F01 a case function registered twice' "the case function R1_p is registered twice" \
    put results/cases-expected.txt R1_p
  PLANT_PROBLEMS=1 plant 'F01 a case logged by a function nobody registered' \
    "a case was logged by rogue, which is not in cases-expected.txt" \
    put results/cases.tsv $'R1\tP\tPASS\t[UC-001.S1] rogue\trogue'
  PLANT_PROBLEMS=1 plant 'F01 a case line that names no function' "a line of cases.tsv names no case function" \
    put results/cases.tsv $'R1\tP\tPASS\t[UC-001.S1] anonymous\t'
}

plant_tools() {
  PLANT_PROBLEMS=2 plant 'a tool never refused' "the tool one.tool was never called with a refused call" \
    drop results/tools-hit.tsv error
  PLANT_PROBLEMS=1 plant 'a tool served and not listed' "tools/list serves 'extra.tool'" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool","description":"d"},{"name":"extra.tool"}]}}'
  PLANT_PROBLEMS=1 plant 'A07 a tool hidden by the order of its properties' "tools/list serves 'hidden.tool'" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"description":"d","name":"one.tool"},'\
'{"description":"d","name":"hidden.tool"}]}}'
  PLANT_PROBLEMS=1 plant 'A08 a tool with no security call' "the tool one.tool has no security ([SEC]) call" \
    drop results/tools-hit.tsv $'one.tool\terror\tS'
  PLANT_PROBLEMS=1 plant 'F12 a tool that tools/list names twice' "tools/list serves 'one.tool' more than once" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},{"name":"one.tool"}]}}'
  PLANT_PROBLEMS=1 plant 'F28 a call that was neither accepted nor refused' \
    "the tool one.tool has a call that was neither accepted nor refused" \
    put results/tools-hit.tsv $'one.tool\tinvalid\tN'
  PLANT_PROBLEMS=2 plant 'F29 a security call that proves nothing' "the tool one.tool has no security ([SEC]) call" \
    overwrite results/tools-hit.tsv $'one.tool\tok\tP\none.tool\terror\tN\none.tool\tinvalid\tS'
}

plant_routes
plant_documents
plant_sources
plant_scan
plant_cases
plant_functions
plant_tools
if [ "$FAILS" -gt 0 ]; then
  echo "coverage self-test: FAILED ($FAILS plant(s) not refused or control(s) refused)" >&2
  exit 1
fi
echo "coverage self-test: PASS every planted failure was refused and every control passed"
