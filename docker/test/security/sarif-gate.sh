#!/usr/bin/env bash
# The gate over a SARIF file (stage sast, docs/testing.md "SAST"). A pure script: it reads the file it is given and
# prints and decides; it starts no tool. The document is read by jsonflat.awk, never by a text search.
#
#   sarif-gate.sh results <sarif>              one line per result: level, rule id, file, line (tab separated)
#   sarif-gate.sh info <sarif>                 the tool, its version and the query packs the run used
#   sarif-gate.sh gate <sarif>                 the results, then exit 1 when one is at the severity floor (level
#                                              error) or has no level the rule can give (fail closed), 0 otherwise
#   sarif-gate.sh classes <classes.tsv> <sarif>  each row of classes.tsv is "class<TAB>file<TAB>rule id pattern": the
#                                              class counts as run only when a result of that file has a rule id that
#                                              matches the pattern; prints "class<TAB>rule id", exit 1 when one did not
# The level of a result is its own level, else the default level of its rule (CodeQL gives the level on the rule, in
# the driver or in a query pack extension). Exit status: 0 passed, 1 refused by the gate, 2 usage, 3 unreadable file.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly here

usage() {
  echo "usage: sarif-gate.sh <results <sarif>|info <sarif>|gate <sarif>|classes <classes.tsv> <sarif>>" >&2
  exit 2
}

unreadable() {
  echo "sarif-gate.sh: unreadable: $*" >&2
  exit 3
}

# flat <file>: the flattened document; a file that is missing, empty or not JSON, or a document with no run of a
# tool, is refused (a gate that read nothing must never read as a gate that found nothing).
flat() {
  local out
  [ -f "$1" ] || unreadable "no such file: $1"
  out="$(LC_ALL=C awk -f "$here/jsonflat.awk" < "$1")" || unreadable "$1 could not be read"
  case "$out" in
    '!MALFORMED'*) unreadable "$1: ${out#!MALFORMED }" ;;
  esac
  # grep reads all of its input (no -q): a grep that quits at the first match would break the pipe under pipefail
  printf '%s\n' "$out" | grep -c '^runs\.0\.tool\.driver\.name'"$(printf '\t')" > /dev/null \
    || unreadable "$1 holds no run of a tool"
  printf '%s\n' "$out"
}

results_of() {
  flat "$1" | LC_ALL=C awk -F '\t' '
    $1 ~ /\.rules\.[0-9]+\.id$/ { p = $1; sub(/\.id$/, "", p); prefix[$2] = p }
    $1 ~ /\.rules\.[0-9]+\.defaultConfiguration\.level$/ {
      p = $1; sub(/\.defaultConfiguration\.level$/, "", p); dl[p] = $2
    }
    match($1, /^runs\.[0-9]+\.results\.[0-9]+/) {
      rk = substr($1, 1, RLENGTH); rest = substr($1, RLENGTH + 2)
      if (rest == "ruleId") { rid[rk] = $2; order[++nr] = rk }
      if (rest == "level") own[rk] = $2
      if (rest == "locations.0.physicalLocation.artifactLocation.uri") uri[rk] = $2
      if (rest == "locations.0.physicalLocation.region.startLine") line[rk] = $2
    }
    END {
      for (i = 1; i <= nr; i++) {
        rk = order[i]; lev = own[rk]
        if (lev == "") lev = dl[prefix[rid[rk]]]
        if (lev == "") lev = "unresolved"
        print lev "\t" rid[rk] "\t" uri[rk] "\t" line[rk]
      }
    }'
}

info_of() {
  flat "$1" | LC_ALL=C awk -F '\t' '
    $1 == "runs.0.tool.driver.name" { print "tool\t" $2 }
    $1 == "runs.0.tool.driver.semanticVersion" || $1 == "runs.0.tool.driver.version" { print "version\t" $2 }
    $1 ~ /^runs\.0\.tool\.extensions\.[0-9]+\.name$/ { k = $1; sub(/\.name$/, "", k); name[k] = $2; order[++n] = k }
    $1 ~ /^runs\.0\.tool\.extensions\.[0-9]+\.semanticVersion$/ {
      k = $1; sub(/\.semanticVersion$/, "", k); ver[k] = $2
    }
    END { for (i = 1; i <= n; i++) print "pack\t" name[order[i]] "\t" ver[order[i]] }'
}

gate() {
  local found floor
  found="$(results_of "$1")"
  [ -z "$found" ] || printf '%s\n' "$found"
  floor="$(printf '%s\n' "$found" | LC_ALL=C awk -F '\t' '$1 == "error" || $1 == "unresolved"' | wc -l | tr -d ' ')"
  echo "sarif-gate: $(printf '%s\n' "$found" | grep -c . || true) result(s), $floor at the severity floor (level error)"
  [ "$floor" -eq 0 ] || { echo "sarif-gate: FAILED: a result is at the severity floor" >&2; exit 1; }
}

classes() {
  local tsv="$1" found missing=0 class file pattern hit
  [ -f "$tsv" ] || unreadable "no such file: $tsv"
  found="$(results_of "$2")"
  while IFS=$'\t' read -r class file pattern; do
    [ -n "$class" ] || continue
    hit="$(printf '%s\n' "$found" | LC_ALL=C awk -F '\t' -v f="$file" -v re="$pattern" \
      'substr($3, length($3) - length(f) + 1) == f && $2 ~ re { print $2; exit }')"
    if [ -n "$hit" ]; then
      printf '%s\t%s\n' "$class" "$hit"
    else
      echo "sarif-gate: FAILED: the rule class '$class' did not fire on $file (pattern $pattern)" >&2
      missing=1
    fi
  done < "$tsv"
  [ "$missing" -eq 0 ] || exit 1
}

case "${1:-}:$#" in
  results:2) results_of "$2" ;;
  info:2) info_of "$2" ;;
  gate:2) gate "$2" ;;
  classes:3) classes "$2" "$3" ;;
  *) usage ;;
esac
