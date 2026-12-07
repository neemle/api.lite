#!/usr/bin/env bash
# Runs every regression guard of this folder (the reviewer artifacts of APIL-25 section 803: a01 to a11 of round 4, one
# file each, and r6-reviewer-blocks.sh of round 6, nine blocks in one file) and never stops at the first. A guard of
# round 4 prints "ARTIFACT-Axx OK" and exits 0 when the harness refuses what it plants, exits 1 when the harness
# accepts it and 2 when the guard itself could not run; the file of round 6 prints one verdict line per row and a last
# line, and exits like a self-test (0, or 1 when a row failed). This runner prints the last lines of each guard and
# exits 1 when any guard did not exit 0. A step of the self-test of stage curl-dev.
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
status=0
for file in "$here"/a[0-9][0-9]-*.sh "$here"/r[0-9]-*.sh; do
  out="$(bash "$file" 2>&1)"
  code=$?
  printf '== %s exit=%s\n%s\n' "${file##*/}" "$code" "$out" | tail -n 30
  [ "$code" -eq 0 ] || status=1
done
exit "$status"
