#!/usr/bin/env bash
# The coverage check of the stage-3 curl suite (docs/testing.md, "The curl suite"): it proves that 100% of the routes
# of the route list were hit by curl cases that passed, and fails when a route of the demo has no test.
#
#   coverage.sh check <suite folder> <results folder> <served openapi.json> <demo source folder>
#   coverage.sh self-test
#
# check reads what the run wrote (<results>/cases.tsv, tools-hit.tsv, tools-list.json) and the document the demo served
# against the inventory (<suite>/routes.txt and tools.txt, SPEC-010 of the requirements-of-record spec), and reports
# every problem it finds:
#   - a route of the inventory has no passing positive (P), negative (N) or security (S) case, or none of its passing
#     cases cites a use case of that route;
#   - a case failed, names a route the inventory does not list, or carries a title without [UC-###] (a security case
#     also needs [SEC]);
#   - the demo serves a route the inventory does not list: an operation of the served /openapi.json, or a Map* call in
#     demo/*.cs, with no row in routes.txt (this is what a new route does until it gets a row and its cases), or a row
#     of kind generated the document no longer serves;
#   - a tool of tools/list is not in tools.txt, or a tool of tools.txt was never called with an accepted call and with
#     a refused one.
# self-test runs check on a small fixture that is clean, then plants each of those failures and requires the check to
# refuse it with its own message.
set -euo pipefail

PROBLEMS=()
SUITE=""
CASES=""
readonly MAP_CALL='Map(Get|Post|Put|Delete|Patch|Methods|Group|Fallback)[[:space:]]*\('

problem() { PROBLEMS+=("$*"); }

# rows <file>: the lines of routes.txt or tools.txt that are not comments.
rows() { grep -vE '^[[:space:]]*(#|$)' "$1" || true; }

# check_inventory <routes.txt>: every row has a known kind and a use case; no id and no method+path is listed twice.
check_inventory() {
  local id method path kind ucs dup
  while read -r id method path kind ucs; do
    case "$kind" in generated | library | app) ;; *) problem "routes.txt: $id has the unknown kind '$kind'" ;; esac
    [ -n "$ucs" ] || problem "routes.txt: $id lists no use case"
  done < <(rows "$1")
  while read -r dup; do
    [ -z "$dup" ] || problem "routes.txt lists '$dup' twice"
  done < <(rows "$1" | awk '{ print $1; print $2, $3 }' | sort | uniq -d)
}

# check_route <id> <method> <path> <kind> <ucs>: a passing P, N and S case, one of them citing a use case of the route.
check_route() {
  local id="$1" ucs="$5" passed class name uc cited=no
  passed="$(awk -F'\t' -v r="$id" '$1 == r && $3 == "PASS"' "$CASES")"
  for class in P:positive N:negative S:security; do
    name="${class#*:}"
    [ -n "$(awk -F'\t' -v c="${class%%:*}" '$2 == c' <<< "$passed")" ] ||
      problem "$id has no passing $name (${class%%:*}) case"
  done
  for uc in $(tr ',' ' ' <<< "$ucs"); do
    if grep -qF "[$uc" <<< "$passed"; then cited=yes; fi
  done
  [ "$cited" = yes ] || problem "$id: no passing case cites a use case of the route ($ucs)"
}

# check_case <route> <class> <result> <title> <known route ids>: one case of cases.tsv.
check_case() {
  grep -qx "$1" <<< "$5" || problem "a case names the route $1, which routes.txt does not list: $4"
  [ "$3" = PASS ] || problem "failed: $1 $2 $4"
  [[ "$4" == "[UC-"* || "$4" == "[SEC][UC-"* ]] || problem "the title does not cite a use case: $4"
  [ "$2" != S ] || [[ "$4" == "[SEC]"* ]] || problem "a security case without [SEC]: $4"
}

# check_cases <routes.txt> <cases.tsv>: coverage per route, then every case.
check_cases() {
  local line known id class result title
  CASES="$2"
  while read -r line; do
    # shellcheck disable=SC2086 # a row is a list of words on purpose
    check_route $line
  done < <(rows "$1")
  known="$(rows "$1" | awk '{ print $1 }')"
  while IFS=$'\t' read -r id class result title; do
    check_case "$id" "$class" "$result" "$title" "$known"
  done < "$2"
}

# walk_openapi: reads a JSON document on standard input and prints "METHOD /path" of each operation under paths. A
# small walk over the library's own compact output: strings, a key is a string followed by a colon, depth by braces.
walk_openapi() {
  awk '{ doc = doc $0 }
  END {
    n = length(doc); depth = 0; instr = 0; buf = ""
    for (i = 1; i <= n; i++) {
      c = substr(doc, i, 1)
      if (instr && c == "\\") { buf = buf substr(doc, i, 2); i++ }
      else if (instr && c != "\"") buf = buf c
      else if (instr) {
        instr = 0
        if (substr(doc, i + 1, 1) != ":") continue
        key[depth] = buf
        if (depth == 3 && key[1] == "paths" && buf ~ /^(get|put|post|delete|patch|head|options)$/)
          print toupper(buf), key[2]
      }
      else if (c == "\"") { instr = 1; buf = "" }
      else if (c == "{" || c == "[") depth++
      else if (c == "}" || c == "]") depth--
    }
  }'
}

# check_openapi <routes.txt> <openapi.json>: the served operations and the rows of kind generated are the same set.
check_openapi() {
  local served listed op
  served="$(walk_openapi < "$2" | sort -u)"
  listed="$(rows "$1" | awk '$4 == "generated" { print $2, $3 }' | sort -u)"
  [ -n "$served" ] || problem "no operation could be read from the served /openapi.json"
  while read -r op; do
    [ -z "$op" ] || grep -qxF "$op" <<< "$listed" ||
      problem "the demo serves '$op' (in /openapi.json), routes.txt has no such route"
  done <<< "$served"
  while read -r op; do
    [ -z "$op" ] || grep -qxF "$op" <<< "$served" ||
      problem "routes.txt lists '$op' but /openapi.json does not serve it"
  done <<< "$listed"
}

# check_sources <routes.txt> <demo folder>: the Map* calls of the demo's own code are the rows of kind app.
check_sources() {
  local calls expected
  calls="$(grep -hv '^[[:space:]]*//' "$2"/*.cs | grep -oE "$MAP_CALL" | wc -l | tr -d ' ')"
  expected="$(rows "$1" | awk '$4 == "app"' | wc -l | tr -d ' ')"
  [ "$calls" = "$expected" ] ||
    problem "demo/*.cs holds $calls Map* call(s) of its own, routes.txt lists $expected app route(s)"
}

# check_tools <tools.txt> <tools-hit.tsv> <tools-list.json>
check_tools() {
  local tool listed
  listed="$(grep -oE '\{"name":"[^"]*","description"' "$3" | sed 's/^{"name":"//; s/","description"$//' |
    sort -u || true)"
  [ -n "$listed" ] || problem "no tool could be read from tools/list"
  while read -r tool; do
    [ -z "$tool" ] || grep -qxF "$tool" "$1" || problem "tools/list serves '$tool', which tools.txt does not list"
  done <<< "$listed"
  while read -r tool; do
    grep -qxF "$tool" <<< "$listed" || problem "tools.txt lists '$tool' but tools/list does not serve it"
    grep -qxF "$(printf '%s\tok' "$tool")" "$2" || problem "the tool $tool was never called with an accepted call"
    grep -qxF "$(printf '%s\terror' "$tool")" "$2" || problem "the tool $tool was never called with a refused call"
  done < <(rows "$1")
}

# report <results folder>: the verdict, and status 1 when there is any problem.
report() {
  local p
  if [ "${#PROBLEMS[@]}" -gt 0 ]; then
    for p in "${PROBLEMS[@]}"; do echo "coverage: PROBLEM $p"; done
    echo "coverage: FAILED (${#PROBLEMS[@]} problem(s))"
    return 1
  fi
  echo "coverage: OK $(rows "$SUITE/routes.txt" | wc -l | tr -d ' ') routes, each with a passing positive, negative" \
    "and security case;" "$(wc -l < "$1/cases.tsv" | tr -d ' ') cases passed;" \
    "every route and tool of the demo is in the inventory"
}

# check <suite> <results> <openapi.json> <demo folder>
check() {
  SUITE="$1"
  check_inventory "$1/routes.txt"
  check_cases "$1/routes.txt" "$2/cases.tsv"
  check_openapi "$1/routes.txt" "$3"
  check_sources "$1/routes.txt" "$4"
  check_tools "$1/tools.txt" "$2/tools-hit.tsv" "$2/tools-list.json"
  report "$2"
}

# --- self-test --------------------------------------------------------------------------------------------------------

# fixture <folder>: a clean demo of two generated routes, one library route and one app route, fully covered.
fixture() {
  local d="$1" r uc
  mkdir -p "$d/suite" "$d/results" "$d/demo"
  printf '%s\n' 'R1 GET /a generated UC-001' 'R2 POST /a generated UC-002' 'R3 GET /doc library UC-007' \
    'R4 GET /own app UC-020' > "$d/suite/routes.txt"
  printf '%s\n' 'one.tool' > "$d/suite/tools.txt"
  while read -r r uc; do
    printf '%s\tP\tPASS\t[%s.S1] positive\n%s\tN\tPASS\t[%s.S1] negative\n' "$r" "$uc" "$r" "$uc"
    printf '%s\tS\tPASS\t[SEC][%s.S1] security\n' "$r" "$uc"
  done > "$d/results/cases.tsv" <<< $'R1 UC-001\nR2 UC-002\nR3 UC-007\nR4 UC-020'
  printf 'one.tool\tok\none.tool\terror\n' > "$d/results/tools-hit.tsv"
  printf '%s' '{"tools":[{"name":"one.tool","description":"d"}]}' > "$d/results/tools-list.json"
  printf '%s' '{"paths":{"/a":{"get":{"x":{}},"post":{"x":{}}}},"components":{"schemas":{}}}' > "$d/openapi.json"
  printf '%s\n' 'app.MapGet("/own", () => 1);' '// app.MapPost("/commented", () => 1);' > "$d/demo/Program.cs"
}

# run_check <fixture folder>: the check, in a process of its own, on that fixture.
run_check() {
  bash "${BASH_SOURCE[0]}" check "$1/suite" "$1/results" "$1/openapi.json" "$1/demo"
}

# plant <name> <expected message> <command...>: a fresh fixture, the command run in it; check must refuse it (exit 1)
# with that message.
plant() {
  local name="$1" expect="$2" dir out status=0
  shift 2
  dir="$(mktemp -d)"
  fixture "$dir"
  (cd "$dir" && "$@")
  out="$(run_check "$dir" 2>&1)" || status=$?
  rm -rf "$dir"
  if [ "$status" -ne 1 ] || ! grep -qF -- "$expect" <<< "$out"; then
    echo "coverage self-test: '$name' was NOT refused as '$expect' (exit $status): $out" >&2
    return 1
  fi
  echo "coverage self-test: '$name' refused: $expect"
}

# put <file> <line>: appends a line. drop <file> <text>: deletes the lines that hold the text.
put() { printf '%s\n' "$2" >> "$1"; }
drop() {
  grep -vF -- "$2" "$1" > "$1.new" || true
  mv "$1.new" "$1"
}

plant_routes() {
  plant 'a route planted in /openapi.json' "the demo serves 'GET /planted'" \
    sed -i.bak 's#"/a":{#"/planted":{"get":{}},"/a":{#' openapi.json
  plant 'a Map call planted in the demo code' "demo/*.cs holds 2 Map* call(s)" \
    put demo/Program.cs 'app.MapGet("/planted", () => 1);'
  plant 'a route the demo no longer serves' "routes.txt lists 'POST /a' but /openapi.json does not serve it" \
    sed -i.bak 's#"post":{"x":{}}#"head":{"x":{}}#' openapi.json
  plant 'a route with no case at all' "R5 has no passing positive (P) case" \
    put suite/routes.txt 'R5 GET /new generated UC-001'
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
}

plant_tools() {
  plant 'a tool never refused' "the tool one.tool was never called with a refused call" drop results/tools-hit.tsv error
  plant 'a tool served and not listed' "tools/list serves 'extra.tool'" \
    sed -i.bak 's#"tools":\[#"tools":[{"name":"extra.tool","description":"d"},#' results/tools-list.json
}

self_test() {
  local dir
  dir="$(mktemp -d)"
  fixture "$dir"
  if ! run_check "$dir" > "$dir/clean.log" 2>&1; then
    echo "coverage self-test: the clean fixture was refused:" >&2
    cat "$dir/clean.log" >&2
    exit 1
  fi
  rm -rf "$dir"
  echo "coverage self-test: the clean fixture passes"
  plant_routes
  plant_cases
  plant_tools
  echo "coverage self-test: PASS every planted failure was refused"
}

case "${1:-}" in
  check)
    [ "$#" -eq 5 ] || { echo "usage: coverage.sh check <suite> <results> <openapi.json> <demo folder>" >&2; exit 2; }
    check "$2" "$3" "$4" "$5"
    ;;
  self-test) self_test ;;
  *)
    echo "usage: coverage.sh <check ...|self-test>" >&2
    exit 2
    ;;
esac
