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
#   - a case failed (the last line of cases.tsv too), names a route the inventory does not list, has a class other than
#     P, N, S, or carries a title without a leading [UC-###] tag (a security case also needs [SEC]; only a leading tag
#     cites a use case, and only by its id); the case functions registered in cases-expected.txt and the functions
#     named in the fifth column of cases.tsv are not the same list, or a name is in one of them twice;
#   - the demo serves a route the inventory does not list: an operation of the served /openapi.json (read with the
#     strict JSON walk of jsonwalk.awk, which refuses a document that is not one well-formed object), or a Map* call in
#     the demo's sources, with no row in routes.txt (this is what a new route does until it gets a row and its cases);
#     or a row the demo no longer serves; or the same operation or call more often than the inventory lists it;
#   - a tool of tools/list (read by name from result.tools, strictly, whatever the order of its properties) is not in
#     tools.txt or is listed twice, or a tool of tools.txt lacks an accepted call, a refused call or a security case
#     call, or has a call that was neither accepted nor refused; a record of tools-hit.tsv is not tool, kind, class;
#   - a file the run should have written is missing or empty.
# The self-test of this check is coverage-selftest.sh.
#
# The scan of the sources is static and fails closed. It reads the .cs files of the demo folder (not bin, obj or gen)
# through cs-strip.awk, which removes comments and makes the text of every string inert (so a string can neither be a
# call nor hide one) and refuses what it does not model: an interpolated raw or verbatim string, a preprocessor
# directive, anything not closed. In what is left it lists every call of Map and of MapName other than MapApiLite with
# its first argument; that list must be exactly the `source` column of the app rows of routes.txt, with the same number
# of calls per entry, so an extra verb, a MapGroup, a call split over lines, a helper that maps routes, a second call of
# the same entry or a route in another file shows up as a difference. A generic MapName<T> call and a name that starts
# with Map and is not called are refused, not counted. It is a guard for the repository's own demo sources, not a C#
# parser: one call that registers several routes (MapMethods with a list of verbs) is one call, and routes that reach
# the server by other means (reflection, another assembly, middleware) are not seen. The routes the library maps
# itself (R8, R9: kind library) are classified by hand.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/jsonwalk.sh
source "$here/jsonwalk.sh"
PROBLEMS=()
WALKED=""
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

# title_ucs <title>: the use-case ids in the leading [..] tags of a title (the optional [SEC] first), one per line. A
# [UC-...] anywhere else in the title cites nothing.
title_ucs() {
  local t="${1#\[SEC\]}" re='^\[(UC-[0-9]{3}(\.[A-Za-z0-9]+)?)\](.*)$'
  while [[ "$t" =~ $re ]]; do
    echo "${BASH_REMATCH[1]}"
    t="${BASH_REMATCH[3]}"
  done
}

# check_route <id> <method> <path> <kind> <ucs>: a passing P, N and S case, one of them citing a use case of the route
# (the id of a tag, up to its first dot, is that use case).
check_route() {
  local id="$1" ucs="$5" passed class name uc tag title cited=no
  passed="$(R="$id" awk -F'\t' '$1 == ENVIRON["R"] && $3 == "PASS"' "$CASES")"
  for class in P:positive N:negative S:security; do
    name="${class#*:}"
    [ -n "$(awk -F'\t' -v c="${class%%:*}" '$2 == c' <<< "$passed")" ] ||
      problem "$id has no passing $name (${class%%:*}) case"
  done
  while IFS=$'\t' read -r _ _ _ title _; do
    for tag in $(title_ucs "$title"); do
      for uc in $(tr ',' ' ' <<< "$ucs"); do [ "${tag%%.*}" != "$uc" ] || cited=yes; done
    done
  done <<< "$passed"
  [ "$cited" = yes ] || problem "$id: no passing case cites a use case of the route ($ucs)"
}

# check_case <route> <class> <result> <title> <known route ids>: one case of cases.tsv.
check_case() {
  grep -qx "$1" <<< "$5" || problem "a case names the route $1, which routes.txt does not list: $4"
  [ "$3" = PASS ] || problem "failed: $1 $2 $4"
  [[ "$2" =~ ^[PNS]$ ]] || problem "a case has the class '$2', which is none of P, N, S: $4"
  [ -n "$(title_ucs "$4")" ] || problem "the title does not cite a use case: $4"
  [ "$2" != S ] || [[ "$4" == "[SEC]"* ]] || problem "a security case without [SEC]: $4"
}

# check_count <results folder>: the case functions the suite registered (cases-expected.txt) and the functions that
# logged a case (the fifth column of cases.tsv) are the same list, and each name is in it once: every case function ran
# exactly once and logged exactly one case.
check_count() {
  local f="$1/cases-expected.txt" ran name
  if [ ! -s "$f" ]; then
    problem "cases-expected.txt is missing or empty: the case functions the suite ran are not known"
    return
  fi
  ran="$(awk -F'\t' '{ print $5 }' "$CASES")"
  [ "$(awk -F'\t' '$5 == "" { n++ } END { print n + 0 }' "$CASES")" -eq 0 ] ||
    problem "a line of cases.tsv names no case function"
  while read -r name; do
    [ -z "$name" ] || problem "the case function $name is registered twice in cases-expected.txt"
  done < <(sort "$f" | uniq -d)
  while read -r name; do
    [ -z "$name" ] || problem "the case function $name logged more than one case"
  done < <(sort <<< "$ran" | uniq -d)
  while read -r name; do
    [ -z "$name" ] || problem "the case function $name was registered and logged no case"
  done < <(comm -23 <(sort -u "$f") <(sort -u <<< "$ran"))
  while read -r name; do
    [ -z "$name" ] || problem "a case was logged by $name, which is not in cases-expected.txt"
  done < <(comm -13 <(sort -u "$f") <(sort -u <<< "$ran"))
}

# check_cases <routes.txt> <results folder>: coverage per route, then every case, then the count.
check_cases() {
  local line known id class result title fn
  CASES="$2/cases.tsv"
  [ -s "$CASES" ] || { problem "cases.tsv is missing or empty ($CASES)"; return; }
  while read -r line; do
    # shellcheck disable=SC2086 # a row is a list of words on purpose
    check_route $line
  done < <(rows "$1")
  known="$(rows "$1" | awk '{ print $1 }')"
  while IFS=$'\t' read -r id class result title fn || [ -n "$id$class$result$title$fn" ]; do
    check_case "$id" "$class" "$result" "$title" "$known"
  done < "$CASES"
  check_count "$2"
}

# walk <mode> <file>: jsonwalk.awk over a document (json_walk of jsonwalk.sh: a document that is not valid UTF-8 or
# strict JSON, and a reader that fails, give "!MALFORMED ...").
walk() { json_walk "$1" < "$2"; }

# read_walk <label> <mode> <file>: the walk of a document of the run into WALKED, or a problem (a file that is
# missing or empty, a document that is not one strict JSON object) and status 1.
read_walk() {
  if [ ! -s "$3" ]; then
    problem "$1 is missing or empty ($3)"
    return 1
  fi
  WALKED="$(walk "$2" "$3")"
  if [[ "$WALKED" == '!MALFORMED'* ]]; then
    problem "$1 is not strict JSON: ${WALKED#'!MALFORMED '}"
    return 1
  fi
}

# check_openapi <routes.txt> <openapi.json>: the served operations and the rows of kind generated are the same set, and
# the document names no operation twice.
check_openapi() {
  local served listed op
  read_walk "the served /openapi.json" operations "$2" || return 0
  served="$WALKED"
  listed="$(rows "$1" | awk '$4 == "generated" { print $2, $3 }' | sort -u)"
  [ -n "$served" ] || problem "no operation could be read from the served /openapi.json"
  while read -r op; do
    [ -z "$op" ] || problem "the served /openapi.json names '$op' more than once"
  done < <(sort <<< "$served" | uniq -d)
  while read -r op; do
    [ -z "$op" ] || grep -qxF "$op" <<< "$listed" ||
      problem "the demo serves '$op' (in /openapi.json), routes.txt has no such route"
  done < <(sort -u <<< "$served")
  while read -r op; do
    [ -z "$op" ] || grep -qxF "$op" <<< "$served" ||
      problem "routes.txt lists '$op' but /openapi.json does not serve it"
  done <<< "$listed"
}

# lex_sources <demo folder>: the demo's own .cs files (not bin, obj, gen), each one through cs-strip.awk.
lex_sources() {
  find "$1" -name '*.cs' -not -path '*/bin/*' -not -path '*/obj/*' -not -path '*/gen/*' -print0 |
    xargs -0 -r -n1 awk -f "$here/cs-strip.awk"
}

# map_calls <code>: every Map / MapName call but MapApiLite with its first argument, one per line, sorted. The lines
# are joined, so a call split over lines is one call.
map_calls() {
  tr '\n' ' ' <<< "$1" | tr -s '[:space:]' ' ' | { grep -oE '\bMap[A-Za-z0-9_]*[[:space:]]*\([^,)]*' || true; } |
    sed 's/[[:space:]]*([[:space:]]*/(/; s/[[:space:]]*$//' | { grep -vE '^MapApiLite[(<]' || true; } | sort
}

# map_names <code>: every name that starts with Map (but MapApiLite) with the first character after it, which is ( for
# a call; anything else is a problem, because the scan counts calls: a generic call or a method group is not one.
map_names() {
  local tok name next
  while read -r tok; do
    name="${tok%%[!A-Za-z0-9_]*}"
    next="${tok: -1}"
    [[ "$name" != MapApiLite* && "$next" != "(" ]] || continue
    if [ "$next" = "<" ]; then problem "the demo code makes the generic call $name<...>, which the scan does not model"
    else problem "the demo code uses the name $name without calling it, which the scan does not model"; fi
  done < <(tr '\n' ' ' <<< "$1" | { grep -oE '\bMap[A-Za-z0-9_]*[[:space:]]*[^[:space:]]' || true; })
}

# count_of <call>: reads "uniq -c" lines and prints the count of that call, nothing when it is not there.
count_of() { C="$1" awk '{ n = $1; $1 = ""; sub(/^ /, ""); if ($0 == ENVIRON["C"]) print n }'; }

# scan_refusals <lexed sources>: a problem for every form the lexer refused; status 1 when there was one.
scan_refusals() {
  local line refused=1
  while IFS= read -r line; do
    problem "the scan of the demo code refuses a form it does not model: ${line#@@UNMODELLED@@ }"
    refused=0
  done < <(grep '^@@UNMODELLED@@' <<< "$1" || true)
  return "$refused"
}

# check_sources <routes.txt> <demo folder>: the calls the demo's code makes are the source column of the app rows, each
# the same number of times (a second MapGet of the same path is a second route).
check_sources() {
  local lexed code found listed call n_found n_listed
  lexed="$(lex_sources "$2")"
  ! scan_refusals "$lexed" || return 0
  code="$(grep -v '^@@UNMODELLED@@' <<< "$lexed" || true)"
  map_names "$code"
  found="$(map_calls "$code" | uniq -c)"
  listed="$(rows "$1" | awk '$4 == "app" { print $6 }' | sort | uniq -c)"
  while read -r call; do
    [ -z "$call" ] && continue
    n_found="$(count_of "$call" <<< "$found")"
    n_listed="$(count_of "$call" <<< "$listed")"
    if [ -z "$n_listed" ]; then problem "the demo code calls $call but routes.txt lists no app route for it"
    elif [ "$n_found" != "$n_listed" ]; then
      problem "the demo code calls $call $n_found time(s), routes.txt lists $n_listed app route(s) for it"
    fi
  done < <(sed 's/^ *[0-9]* //' <<< "$found")
  while read -r call; do
    [ -z "$call" ] && continue
    [ -n "$(count_of "$call" <<< "$found")" ] ||
      problem "routes.txt lists the app route $call but the demo code does not call it"
  done < <(sed 's/^ *[0-9]* //' <<< "$listed")
}

# check_tool <tool> <tools-hit.tsv>: an accepted call, a refused call of a negative case (the refusal of a security
# case does not count, it would hide a tool that lost its own refusal case) and a call of a security case. A call that
# was neither accepted nor refused (kind invalid: no 200 result, no 4xx/5xx, no isError) counts for nothing and is a
# problem; the security call must be a valid one.
check_tool() {
  local seen
  seen="$(T="$1" awk -F'\t' '$1 == ENVIRON["T"] { print $2 "\t" $3 }' "$2")"
  grep -q '^invalid' <<< "$seen" && problem "the tool $1 has a call that was neither accepted nor refused"
  grep -q '^ok' <<< "$seen" || problem "the tool $1 was never called with an accepted call"
  grep -qE "^error$(printf '\t')N\$" <<< "$seen" || problem "the tool $1 was never called with a refused call (class N)"
  grep -qE "^(ok|error)$(printf '\t')S\$" <<< "$seen" || problem "the tool $1 has no security ([SEC]) call"
  return 0
}

# check_hits <tools.txt> <tools-hit.tsv>: every record is "<tool>TAB<ok|error|invalid>TAB<P|N|S>" of a tool of
# tools.txt, the last one too; a record that is not, is a problem, not an ignored line.
check_hits() {
  local line tab=$'\t' re name
  re="^([^$tab]+)$tab(ok|error|invalid)$tab[PNS]\$"
  while IFS= read -r line || [ -n "$line" ]; do
    if [[ ! "$line" =~ $re ]]; then
      problem "tools-hit.tsv holds a record that is none of tool, kind, class: ${line:0:100}"
      continue
    fi
    name="${BASH_REMATCH[1]}"
    rows "$1" | grep -qxF -- "$name" || problem "tools-hit.tsv records a call of '$name', which tools.txt does not list"
  done < "$2"
}

# check_tools <tools.txt> <tools-hit.tsv> <tools-list.json>: tools/list and the inventory name the same tools, and
# tools/list names none twice.
check_tools() {
  local tool listed
  read_walk "the tools/list answer" tools "$3" || return 0
  listed="$WALKED"
  [ -n "$listed" ] || problem "no tool could be read from tools/list"
  [ -s "$2" ] || { problem "tools-hit.tsv is missing or empty ($2)"; return; }
  check_hits "$1" "$2"
  while IFS= read -r tool; do
    [ -z "$tool" ] || problem "tools/list serves '$tool' more than once"
  done < <(sort <<< "$listed" | uniq -d)
  while IFS= read -r tool; do
    rows "$1" | grep -qxF -- "$tool" || problem "tools/list serves '$tool', which tools.txt does not list"
  done < <(sort -u <<< "$listed")
  while IFS= read -r tool; do
    grep -qxF -- "$tool" <<< "$listed" || problem "tools.txt lists '$tool' but tools/list does not serve it"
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
    "every operation of the served /openapi.json, every Map call the scan of the demo's .cs files models and every" \
    "tool of tools/list is in the inventory"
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
