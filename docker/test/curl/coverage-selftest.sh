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
# The third round (comment 1805914f of APIL-25, R3-nn) adds the forms of C# that the scan must read or refuse (verbatim,
# raw and interpolated strings, a generic call, a method group, a directive, a comment that is not closed, a string that
# spells a call), the last line of cases.tsv without a newline, tool names the shell would trim, tools-hit.tsv records
# that are none, and use-case ids that only start like the one cited.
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
  PLANT_PROBLEMS=1 plant 'F19 a generic mapping call is refused' 'the generic call MapGrpcService<...>' \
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
  PLANT_PROBLEMS=1 plant 'QA3 a tool whose only refusal is the security call' \
    "the tool one.tool was never called with a refused call" drop results/tools-hit.tsv $'one.tool\terror\tN'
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

# unterminated_failed: the last line of cases.tsv fails and has no newline.
unterminated_failed() {
  replace results/cases.tsv $'R4\tS\tPASS' $'R4\tS\tFAIL' && printf '%s' "$(cat results/cases.tsv)" > results/cases.tsv
}

# mention_only: R3 names UC-007 in the text of its titles, not in a tag.
mention_only() {
  replace results/cases.tsv '[UC-007.S1] positive' '[UC-001.S1] positive, see [UC-007.S1]' &&
    replace results/cases.tsv '[UC-007.S1] negative' '[UC-001.S1] negative, see [UC-007.S1]' &&
    replace results/cases.tsv '[UC-007.S1] security' '[UC-001.S1] security, see [UC-007.S1]'
}

# backslash_tool: the one tool is called a\\b, which a shell read or awk -v would change.
backslash_tool() {
  overwrite suite/tools.txt 'a\\b'
  overwrite results/tools-hit.tsv $'a\\\\b\tok\tP\na\\\\b\terror\tN\na\\\\b\terror\tS'
  overwrite results/tools-list.json '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"a\\b"}]}}'
}

plant_forms() {
  PLANT_PROBLEMS=1 plant 'R3-17 a generic call with a nested type is refused' 'the generic call MapGet<...>' \
    put demo/Program.cs 'app.MapGet<Dictionary<string, int>>("/g", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-17 a generic call with a plain type is refused' 'the generic call MapPost<...>' \
    put demo/Program.cs 'app.MapPost<int>("/g", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-18 a verbatim string that ends in a backslash does not hide the next route' \
    'the demo code calls MapPost("/hidden"' put demo/Program.cs 'var p = @"C:\dir\"; app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-18 a raw string does not hide the next route and holds no route' \
    'the demo code calls MapPost("/hidden"' \
    put demo/Program.cs 'var r = """ app.MapPost("/in", () => 1) "quoted" """; app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-18 an interpolated string with quotes in its holes does not hide the next route' \
    'the demo code calls MapPost("/hidden"' \
    put demo/Program.cs 'var s = $"a {string.Join(",", x)} {(y ? "p" : "q")}"; app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'QA3 a hole with braces of its own ends at its own closing brace' \
    'the demo code calls MapGet("/hidden"' \
    put demo/Program.cs 'var s = $"{new[] {1}.Foo(app.MapGet("/hidden", () => 1))}";'
  PLANT_PROBLEMS=1 plant 'R3-18 an interpolated raw string is refused' 'an interpolated raw string' \
    put demo/Program.cs 'var s = $"""a {x}"""; app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-18 an interpolated verbatim string is refused' 'an interpolated verbatim' \
    put demo/Program.cs 'var s = $@"a {x}"; app.MapPost("/hidden", () => 1);'
}

plant_unmodelled() {
  PLANT_PROBLEMS=1 plant 'R3-19 a block comment that is not closed is refused' 'a block comment that is not closed' \
    put demo/Program.cs '/* app.MapPost("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-19 a preprocessor directive is refused' 'a preprocessor directive' \
    put demo/Program.cs $'#if false\napp.MapPost("/off", () => 1);\n#endif'
  PLANT_PROBLEMS=1 plant 'R3-19 a string that is not closed is refused' 'a string that is not closed' \
    put demo/Program.cs 'var s = "open; app.MapPost("/hidden", () => 1);'
  plant 'R3-19 control: a comment after a verbatim string is no route' CLEAN \
    put demo/Program.cs 'var p = @"C:\dir\"; // app.MapPost("/commented", () => 1);'
  PLANT_PROBLEMS=1 plant 'R3-20 a method group is refused, not counted' 'the name MapPost without calling it' \
    put demo/Program.cs 'var f = app.MapPost;'
  plant 'R3-20 control: a string that spells a call is no route' CLEAN \
    put demo/Program.cs 'var s = "app.MapPost(\"/fake\", () => 1)"; var t = "MapPost";'
  plant 'R3-20 control: the strings of the demo, raw and interpolated, are read' CLEAN \
    put demo/Program.cs 'var j = Json("""{"name":"bolts"}"""); var m = $"{(a ? "none" : string.Join(", ", k))} {{x}}";'
}

plant_results() {
  PLANT_PROBLEMS=2 plant 'R3-21 a failed last case without a newline is refused' 'failed: R4 S' unterminated_failed
  PLANT_PROBLEMS=1 plant 'R3-22 a tool name with a leading space is not the tool' "tools/list serves ' one.tool'" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},{"name":" one.tool"}]}}'
  PLANT_PROBLEMS=1 plant 'R3-22 a tool with an empty name is refused' "the tools/list answer is not strict JSON" \
    overwrite results/tools-list.json \
    '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},{"name":""}]}}'
  plant 'R3-22 control: a tool name with a backslash is read as written' CLEAN backslash_tool
  PLANT_PROBLEMS=1 plant 'R3-23 a record with one field' 'tools-hit.tsv holds a record' \
    put results/tools-hit.tsv one.tool
  PLANT_PROBLEMS=1 plant 'R3-23 a record with another kind' 'tools-hit.tsv holds a record' \
    put results/tools-hit.tsv $'one.tool\tmaybe\tP'
  PLANT_PROBLEMS=1 plant 'R3-23 a record with another class' 'tools-hit.tsv holds a record' \
    put results/tools-hit.tsv $'one.tool\tok\tX'
  PLANT_PROBLEMS=1 plant 'R3-23 a record with a fourth field' 'tools-hit.tsv holds a record' \
    put results/tools-hit.tsv $'one.tool\tok\tP\tx'
  PLANT_PROBLEMS=1 plant 'R3-23 a record of a tool nobody lists' "records a call of 'ghost.tool'" \
    put results/tools-hit.tsv $'ghost.tool\tok\tP'
  PLANT_PROBLEMS=1 plant 'R3-23 a bad last record without a newline' 'tools-hit.tsv holds a record' \
    bash -c "printf 'one.tool\\tbogus\\tP' >> results/tools-hit.tsv"
  PLANT_PROBLEMS=1 plant 'R3-23 no tools-hit.tsv at all' 'tools-hit.tsv is missing or empty' \
    truncate -s 0 results/tools-hit.tsv
  PLANT_PROBLEMS=4 plant 'R3-24 an id that only starts like the one cited cites nothing' \
    'R3: no passing case cites a use case of the route' replace results/cases.tsv '[UC-007.' '[UC-0071.'
  PLANT_PROBLEMS=1 plant 'R3-24 a use case named in the text of a title is no citation' \
    'R3: no passing case cites a use case of the route' mention_only
}

# Round 4 of section 803 (comment c6845cd2 of APIL-25): A07 a descriptor of tools/list with no name, A04 a name spelled
# with a unicode escape, which the C# compiler reads as the character it spells.
plant_round4() {
  PLANT_PROBLEMS=1 plant 'A07 an unnamed tool descriptor in tools/list' "the tools/list answer is not strict JSON" \
    overwrite results/tools-list.json '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},{}]}}'
  PLANT_PROBLEMS=1 plant 'A07 a tool descriptor that is no object' "the tools/list answer is not strict JSON" \
    overwrite results/tools-list.json '{"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"one.tool"},"x"]}}'
  PLANT_PROBLEMS=1 plant 'A04 a Map call spelled with a unicode escape is refused' 'a unicode escape in code' \
    put demo/Program.cs 'app.\u004dapGet("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'A04 a long unicode escape is refused too' 'a unicode escape in code' \
    put demo/Program.cs 'app.\U0000004dapGet("/hidden", () => 1);'
  PLANT_PROBLEMS=1 plant 'A04 a unicode escape in a hole of an interpolated string is refused' \
    'a unicode escape in code' put demo/Program.cs 'var s = $"{app.\u004dapGet("/hidden", () => 1)}";'
  plant 'A04 control: unicode escapes in a string, a character and a comment are no code' CLEAN \
    put demo/Program.cs 'var s = "\u004dapGet"; var c = '"'"'\u0041'"'"'; // \u004dapGet'
}

plant_routes
plant_documents
plant_sources
plant_scan
plant_cases
plant_functions
plant_tools
plant_forms
plant_unmodelled
plant_results
plant_round4
if [ "$FAILS" -gt 0 ]; then
  echo "coverage self-test: FAILED ($FAILS plant(s) not refused or control(s) refused)" >&2
  exit 1
fi
echo "coverage self-test: PASS every planted failure was refused and every control passed"
