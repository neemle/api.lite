#!/usr/bin/env bash
# The gate of the leak profile (stage leak, docs/testing.md "Leak profile"). A pure script: it reads the files it is
# given, prints and decides; it starts no tool.
#
#   leak-verdict.sh extract <counters.csv>   from the CSV a dotnet-counters collect wrote (provider System.Runtime):
#                                            the last sample of the size of generation 2, of the large object heap, of
#                                            the GC heap and the working set, in bytes, as "name<TAB>bytes" lines;
#                                            refuses (exit 3) a file without generation 2 or the large object heap
#   leak-verdict.sh verdict <series.tsv>     <series.tsv> has one line per pass, "pass<TAB>gen2+LOH bytes", the first
#                                            pass being the one after the warm-up; prints the series and the verdict,
#                                            exit 1 on FAIL
#
# The rule, in one place (the constants below): FAIL when the last pass's generation-2 plus large-object-heap size is
# more than GROWTH_PERCENT percent above the first pass AND more than GROWTH_BYTES above it, or when that size is
# strictly higher at each of the last MONOTONIC_PASSES passes than at the one before it. Fewer than MIN_PASSES passes
# is no verdict (exit 3).
# This is a profile for growth under a fixed load, not a proof that nothing leaks (docs/testing.md).
# Exit status: 0 no growth beyond the rule, 1 FAIL, 2 usage, 3 unreadable or too short.
set -euo pipefail

readonly GROWTH_PERCENT=25
readonly GROWTH_BYTES=16777216
readonly MONOTONIC_PASSES=3
readonly MIN_PASSES=4

usage() {
  echo "usage: leak-verdict.sh <extract <counters.csv>|verdict <series.tsv>>" >&2
  exit 2
}

unreadable() {
  echo "leak-verdict.sh: unreadable: $*" >&2
  exit 3
}

# extract <csv>: the counter name is the third column; its unit is the one in parentheses, MB or bytes (B, By). The
# names are matched with their punctuation and case dropped, so the EventCounter spelling ("Gen 2 Size (B)") and the
# metric spelling ("dotnet.gc.last_collection.heap.size" with the tag gc.heap.generation=gen2) both read.
extract() {
  local out
  [ -f "$1" ] || unreadable "no such file: $1"
  out="$(LC_ALL=C awk -F ',' '
    NR == 1 { next }
    {
      raw = $3; v = $NF; gsub(/"/, "", raw); gsub(/"/, "", v)
      if (v !~ /^-?[0-9]+(\.[0-9]+)?([eE][+-]?[0-9]+)?$/) next
      n = tolower(raw); gsub(/[^a-z0-9]/, "", n)
      mult = (raw ~ /\(MB\)/) ? 1048576 : 1
      if (n ~ /gen2/ && n ~ /size/) gen2 = v * mult
      else if (n ~ /loh/ && n ~ /size/) loh = v * mult
      else if (n ~ /gcheapsize/ || (n ~ /heap/ && n ~ /size/ && n !~ /gen[012]/ && n !~ /poh/)) heap = v * mult
      else if (n ~ /workingset/) ws = v * mult
    }
    END {
      if (gen2 != "") printf "gen2\t%.0f\n", gen2
      if (loh != "") printf "loh\t%.0f\n", loh
      if (heap != "") printf "heap\t%.0f\n", heap
      if (ws != "") printf "workingset\t%.0f\n", ws
    }' "$1")"
  printf '%s\n' "$out" | grep -c '^gen2' > /dev/null || unreadable "$1 has no size of generation 2"
  printf '%s\n' "$out" | grep -c '^loh' > /dev/null || unreadable "$1 has no size of the large object heap"
  printf '%s\n' "$out"
}

verdict() {
  [ -f "$1" ] || unreadable "no such file: $1"
  LC_ALL=C awk -F '\t' -v pct="$GROWTH_PERCENT" -v bytes="$GROWTH_BYTES" -v mono="$MONOTONIC_PASSES" \
    -v min="$MIN_PASSES" '
    NF == 2 && $2 ~ /^[0-9]+$/ { n++; v[n] = $2 + 0; printf "pass %s: %d bytes\n", $1, $2 }
    END {
      if (n < min) { printf "leak-verdict: only %d pass(es), at least %d needed\n", n, min > "/dev/stderr"; exit 3 }
      grew = (v[n] > v[1] * (1 + pct / 100)) && (v[n] - v[1] > bytes)
      rising = 1
      for (i = n - mono + 2; i <= n; i++) if (!(v[i] > v[i - 1])) rising = 0
      change = (v[n] - v[1]) * 100 / (v[1] > 0 ? v[1] : 1)
      printf "leak-verdict: first %d, last %d bytes (%+.1f percent)\n", v[1], v[n], change
      printf "leak-verdict: rule 1 (over %d percent and %d bytes): %s; ", pct, bytes, grew ? "hit" : "no"
      printf "rule 2 (strictly rising over the last %d passes): %s\n", mono, rising ? "hit" : "no"
      if (grew || rising) {
        print "leak-verdict: FAIL: the managed heap grows under a fixed load" > "/dev/stderr"
        exit 1
      }
      print "leak-verdict: PASS"
    }' "$1"
}

case "${1:-}:$#" in
  extract:2) extract "$2" ;;
  verdict:2) verdict "$2" ;;
  *) usage ;;
esac
