#!/usr/bin/env bash
# The coverage check of the stage-3 curl suite (docs/testing.md, "The curl suite"): it proves that 100% of the routes
# of the route list were hit by curl cases that passed, and fails when a route of the demo has no test.
#
#   coverage.sh check <suite folder> <results folder> <served openapi.json> <demo source folder>
#
# check reads what the run wrote (<results>/cases.tsv, cases-expected.txt, tools-hit.tsv, tools-list.json) and the
# document the demo served against the inventory (<suite>/routes.txt and tools.txt, SPEC-010 of the
# requirements-of-record spec), and reports every problem it finds:
#   - a route of the inventory has no passing positive (P), negative (N) or security (S) case, or none of its passing
#     cases cites a use case of that route;
#   - a case failed, names a route the inventory does not list, or carries a title without [UC-###] (a security case
#     also needs [SEC]); the number of lines of cases.tsv is not the number of case functions the suite ran;
#   - the demo serves a route the inventory does not list: an operation of the served /openapi.json (read with the JSON
#     walk of jsonwalk.awk, whatever its whitespace), or a Map* call in the demo's sources, with no row in routes.txt
#     (this is what a new route does until it gets a row and its cases); or a row the demo no longer serves;
#   - a tool of tools/list (read by name from result.tools, whatever the order of its properties) is not in
#     tools.txt, or a tool of tools.txt lacks an accepted call, a refused call or a security case call.
# The self-test of this check is coverage-selftest.sh.
#
# The scan of the sources is static and says what it cannot see: it reads the .cs files of the demo folder (not bin,
# obj or gen), joins their lines, drops comment lines and trailing // comments, and lists every call of Map, Map<Name>
# other than MapApiLite with its first argument. That list must be exactly the `source` column of the app rows of
# routes.txt, so an extra verb, a MapGroup, a call split over lines, a helper that maps routes or a route in another
# file shows up as a difference. Routes that reach the server by other means (reflection, another assembly, middleware,
# a block comment) are not seen; the routes the library maps itself (R8, R9: kind library) are classified by hand.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROBLEMS=()
SUITE=""
CASES=""

problem() { PROBLEMS+=("$*"); }

# rows <file>: the lines of routes.txt or tools.txt that are not comments.
rows() { grep -vE '^[[:space:]]*(#|$)' "$1" || true; }

# check_inventory <routes.txt>: every row has a known kind and a use case, an app row names its source call, and no id
# and no method+path is listed twice.
check_inventory() {
  local id method path kind ucs source dup
  while read -r id method path kind ucs source; do
    case "$kind" in generated | library | app) ;; *) problem "routes.txt: $id has the unknown kind '$kind'" ;; esac
    [ -n "$ucs" ] || problem "routes.txt: $id lists no use case"
    [ "$kind" != app ] || [ -n "$source" ] || problem "routes.txt: the app route $id names no source call"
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

# check_count <results folder>: the lines of cases.tsv are the case functions the suite ran, one line each.
check_count() {
  local expected lines
  if [ ! -f "$1/cases-expected.txt" ]; then
    problem "cases-expected.txt is missing: the number of case functions the suite ran is not known"
    return
  fi
  expected="$(tr -d '[:space:]' < "$1/cases-expected.txt")"
  lines="$(wc -l < "$1/cases.tsv" | tr -d ' ')"
  [ "$lines" = "$expected" ] || problem "cases.tsv holds $lines case line(s), the suite ran $expected case function(s)"
}

# check_cases <routes.txt> <results folder>: coverage per route, then every case, then the count.
check_cases() {
  local line known id class result title
  CASES="$2/cases.tsv"
  while read -r line; do
    # shellcheck disable=SC2086 # a row is a list of words on purpose
    check_route $line
  done < <(rows "$1")
  known="$(rows "$1" | awk '{ print $1 }')"
  while IFS=$'\t' read -r id class result title; do
    check_case "$id" "$class" "$result" "$title" "$known"
  done < "$CASES"
  check_count "$2"
}

# walk <mode> <file>: jsonwalk.awk over a document.
walk() { awk -v mode="$1" -f "$here/jsonwalk.awk" < "$2"; }

# check_openapi <routes.txt> <openapi.json>: the served operations and the rows of kind generated are the same set.
check_openapi() {
  local served listed op
  served="$(walk operations "$2" | sort -u)"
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

# map_calls <demo folder>: every Map / Map<Name> call of the demo's own sources but MapApiLite, with its first
# argument, one per line, sorted. Lines are joined first, so a call split over lines is one call.
map_calls() {
  find "$1" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path '*/gen/*' -print0 |
    xargs -0 -r cat |
    { grep -v '^[[:space:]]*//' || true; } | sed 's#[[:space:]]//.*$##' | tr '\n' ' ' | tr -s '[:space:]' ' ' |
    { grep -oE '\bMap([A-Z][A-Za-z]*)?[[:space:]]*\([^,)]*' || true; } |
    sed 's/[[:space:]]*([[:space:]]*/(/; s/[[:space:]]*$//' | { grep -v '^MapApiLite(' || true; } | sort
}

# check_sources <routes.txt> <demo folder>: the calls the demo's code makes are the source column of the app rows.
check_sources() {
  local found listed call
  found="$(map_calls "$2")"
  listed="$(rows "$1" | awk '$4 == "app" { print $6 }' | sort)"
  while read -r call; do
    [ -z "$call" ] || grep -qxF -- "$call" <<< "$listed" ||
      problem "the demo code calls $call but routes.txt lists no app route for it"
  done <<< "$found"
  while read -r call; do
    [ -z "$call" ] || grep -qxF -- "$call" <<< "$found" ||
      problem "routes.txt lists the app route $call but the demo code does not call it"
  done <<< "$listed"
}

# check_tool <tool> <tools-hit.tsv>: an accepted call, a refused call and a call of a security case.
check_tool() {
  local seen
  seen="$(awk -F'\t' -v t="$1" '$1 == t { print $2 "\t" $3 }' "$2")"
  grep -q '^ok' <<< "$seen" || problem "the tool $1 was never called with an accepted call"
  grep -q '^error' <<< "$seen" || problem "the tool $1 was never called with a refused call"
  grep -qF "$(printf '\tS')" <<< "$seen" || problem "the tool $1 has no security ([SEC]) call"
}

# check_tools <tools.txt> <tools-hit.tsv> <tools-list.json>
check_tools() {
  local tool listed
  listed="$(walk tools "$3" | sort -u)"
  [ -n "$listed" ] || problem "no tool could be read from tools/list"
  while read -r tool; do
    [ -z "$tool" ] || grep -qxF "$tool" "$1" || problem "tools/list serves '$tool', which tools.txt does not list"
  done <<< "$listed"
  while read -r tool; do
    grep -qxF "$tool" <<< "$listed" || problem "tools.txt lists '$tool' but tools/list does not serve it"
    check_tool "$tool" "$2"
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
  check_cases "$1/routes.txt" "$2"
  check_openapi "$1/routes.txt" "$3"
  check_sources "$1/routes.txt" "$4"
  check_tools "$1/tools.txt" "$2/tools-hit.tsv" "$2/tools-list.json"
  report "$2"
}

case "${1:-}" in
  check)
    [ "$#" -eq 5 ] || { echo "usage: coverage.sh check <suite> <results> <openapi.json> <demo folder>" >&2; exit 2; }
    check "$2" "$3" "$4" "$5"
    ;;
  *)
    echo "usage: coverage.sh check <suite> <results> <openapi.json> <demo folder>" >&2
    exit 2
    ;;
esac
