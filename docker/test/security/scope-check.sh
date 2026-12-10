#!/usr/bin/env bash
# The scope floor of the SAST run (§801.1 SAST, docs/testing.md "SAST"). A pure script:
#
#   scope-check.sh <sarif> <repo>
#
# <sarif> is the SARIF of the scan: CodeQL lists in it, as notifications of kind successfully-extracted-files, every
# file
# the extractor read, relative to the source root the database was made from. <repo> is this repository: every *.cs
# file of it, except under the names in not_source (caches, results and build output: no first-party source), must be
# among the files the scan read. That list is this script's own and is not read from the scan: a scan that leaves a
# first-party folder out cannot also take it off the list of what it owes. A first-party file the scan did not read, or
# a
# SARIF that lists no file at all, fails. Prints the folders and the number of files expected and read, and the files
# that are missing. Exit status: 0 the scan covers the floor, 1 it does not, 2 usage, 3 unreadable file.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly here

[ "$#" -eq 2 ] || { echo "usage: scope-check.sh <sarif> <repo>" >&2; exit 2; }
readonly sarif="$1" repo="$2"
readonly not_source=(.git .dev-data .dev-temp artifacts bin obj)

[ -f "$sarif" ] || { echo "scope-check.sh: unreadable: no such file: $sarif" >&2; exit 3; }
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

LC_ALL=C awk -f "$here/jsonflat.awk" < "$sarif" > "$work/flat"
if grep -c '^!MALFORMED' "$work/flat" > /dev/null; then
  echo "scope-check.sh: unreadable: $sarif: $(sed 's/^!MALFORMED //' "$work/flat")" >&2
  exit 3
fi
LC_ALL=C awk -F '\t' '
  match($1, /^runs\.[0-9]+\.invocations\.[0-9]+\.toolExecutionNotifications\.[0-9]+/) {
    k = substr($1, 1, RLENGTH); rest = substr($1, RLENGTH + 2)
    if (rest == "descriptor.id" && $2 ~ /successfully-extracted-files$/) ok[k] = 1
    if (rest == "locations.0.physicalLocation.artifactLocation.uri") uri[k] = $2
  }
  END { for (k in ok) if (uri[k] != "") print uri[k] }' "$work/flat" | LC_ALL=C sort -u > "$work/scanned"

prune=()
for name in "${not_source[@]}"; do prune+=(-name "$name" -o); done
(cd "$repo" && find . \( "${prune[@]}" -false \) -prune -o -name '*.cs' -print) | sed 's#^\./##' | LC_ALL=C sort -u \
  > "$work/expected"

folders="$(sed -n 's#/.*##p; /^[^/]*$/p' "$work/expected" | sort -u | paste -sd' ' -)"
echo "scope-check: $(wc -l < "$work/expected" | tr -d ' ') first-party .cs files in the folders: $folders;" \
  "$(wc -l < "$work/scanned" | tr -d ' ') files read by the scan"
if [ ! -s "$work/scanned" ]; then
  echo "scope-check: FAILED: the SARIF lists no file the scan read" >&2
  exit 1
fi
LC_ALL=C comm -23 "$work/expected" "$work/scanned" > "$work/missing"
if [ -s "$work/missing" ]; then
  echo "scope-check: FAILED: first-party files the scan did not read:" >&2
  cat "$work/missing" >&2
  exit 1
fi
echo "scope-check: every first-party .cs file was read by the scan"
