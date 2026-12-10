#!/usr/bin/env bash
# The gate of the leak profile (stage leak, docs/testing.md "Leak profile"). A pure script: it reads the files it is
# given, prints and decides; it starts no tool.
#
#   leak-verdict.sh extract <counters.csv>   from the CSV a dotnet-counters collect wrote (provider System.Runtime):
#                                            the last sample of the size, after the last collection, of each generation
#                                            (gen0, gen1, gen2, loh, poh) and of the working set, in bytes, as
#                                            "name<TAB>bytes" lines, and "survivors": the sum of gen1, gen2, loh and
#                                            poh, which is what the verdict reads (generation 0 is what the last
#                                            allocations left and moves with them). Refuses (exit 3) a file without a
#                                            size of generation 2 or of the large object heap
#   leak-verdict.sh verdict <series.tsv>     <series.tsv> has one line per pass, "pass<TAB>survivors bytes", the first
#                                            pass being the one after the warm-up; prints the series and the verdict,
#                                            exit 1 on FAIL
#
# The rule, in one place (the constants below): FAIL when the last pass's figure is more than GROWTH_PERCENT percent and
# more than GROWTH_BYTES above the first pass's, or when it is higher at each of the last MONOTONIC_PASSES passes than
# at the one before AND has risen by more than MONOTONIC_BYTES over them (a creep of a few kilobytes a pass, which the
# runtime's own buffers show, is not growth). Fewer than MIN_PASSES passes, or a first figure of zero (nothing was
# measured), is no verdict (exit 3). This is a profile for growth under a fixed load, not a proof that nothing leaks
# (docs/testing.md).
# Exit status: 0 no growth beyond the rule, 1 FAIL, 2 usage, 3 unreadable or too short.
set -euo pipefail

readonly GROWTH_PERCENT=25
readonly GROWTH_BYTES=1048576
readonly MONOTONIC_PASSES=3
readonly MONOTONIC_BYTES=262144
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
# names are matched with their punctuation and case dropped, so the metric spelling of .NET 9 and later
# ("dotnet.gc.last_collection.heap.size" with the tag gc.heap.generation=gen2) and the EventCounter spelling
# ("Gen 2 Size (B)") both read. A row about fragmentation or committed memory is not a size of a generation.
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
      if (n ~ /workingset/) { ws = v * mult; next }
      if (n !~ /size/ || n ~ /fragmentation/ || n ~ /committed/) next
      if (n ~ /gen0/) g["gen0"] = v * mult
      else if (n ~ /gen1/) g["gen1"] = v * mult
      else if (n ~ /gen2/) g["gen2"] = v * mult
      else if (n ~ /loh/) g["loh"] = v * mult
      else if (n ~ /poh/) g["poh"] = v * mult
    }
    END {
      if (!("gen2" in g) || !("loh" in g)) exit
      for (k in g) printf "%s\t%.0f\n", k, g[k]
      if (ws != "") printf "workingset\t%.0f\n", ws
      printf "survivors\t%.0f\n", g["gen1"] + g["gen2"] + g["loh"] + g["poh"]
    }' "$1")"
  printf '%s\n' "$out" | grep -c '^survivors' > /dev/null \
    || unreadable "$1 has no size of generation 2 and of the large object heap"
  printf '%s\n' "$out" | sort
}

verdict() {
  [ -f "$1" ] || unreadable "no such file: $1"
  LC_ALL=C awk -F '\t' -v pct="$GROWTH_PERCENT" -v bytes="$GROWTH_BYTES" -v mono="$MONOTONIC_PASSES" \
    -v monobytes="$MONOTONIC_BYTES" -v min="$MIN_PASSES" '
    NF == 2 && $2 ~ /^[0-9]+$/ { n++; v[n] = $2 + 0; printf "pass %s: %d bytes\n", $1, $2 }
    END {
      if (n < min) { printf "leak-verdict: only %d pass(es), at least %d needed\n", n, min > "/dev/stderr"; exit 3 }
      if (v[1] == 0) { print "leak-verdict: the first pass measured no heap at all" > "/dev/stderr"; exit 3 }
      grew = (v[n] > v[1] * (1 + pct / 100)) && (v[n] - v[1] > bytes)
      rising = 1
      for (i = n - mono + 2; i <= n; i++) if (!(v[i] > v[i - 1])) rising = 0
      rose = v[n] - v[n - mono + 1]
      change = (v[n] - v[1]) * 100 / v[1]
      printf "leak-verdict: first %d, last %d bytes (%+.1f percent)\n", v[1], v[n], change
      printf "leak-verdict: rule 1 (over %d percent and %d bytes): %s; ", pct, bytes, grew ? "hit" : "no"
      printf "rule 2 (rising at each of the last %d passes by over %d bytes in all): ", mono, monobytes
      hit2 = rising && rose > monobytes
      printf "%s\n", hit2 ? "hit" : "no"
      if (grew || hit2) {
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
