#!/usr/bin/env bash
# The scope floor of the SAST run (§801.1 SAST, docs/testing.md "SAST"). A pure script:
#
#   scope-check.sh <baseline-info.json> <source root> <repo>
#
# <baseline-info.json> is the file CodeQL keeps in its database: the files the extractor read, relative to the source
# root the database was made from (<source root>, which is stripped when a path is absolute). <repo> is this
# repository: every *.cs file of it, except under the names in not_source (caches, results and build output: no
# first-party source), must be among the files the database holds. That list is this script's own and is not read from
# the scan: a scan that leaves a first-party folder out cannot also take it off the list of what it owes. A first-party
# file the scan did not read, or a database that holds no file at all, fails. Prints the folders and the number of files
# expected and scanned, and the files that are missing. Exit status: 0 the scan covers the floor, 1 it does not,
# 2 usage, 3 unreadable file.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly here

[ "$#" -eq 3 ] || { echo "usage: scope-check.sh <baseline-info.json> <source root> <repo>" >&2; exit 2; }
readonly baseline="$1" source_root="${2%/}" repo="$3"
readonly not_source=(.git .dev-data .dev-temp artifacts bin obj)

[ -f "$baseline" ] || { echo "scope-check.sh: unreadable: no such file: $baseline" >&2; exit 3; }
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

flat="$(LC_ALL=C awk -f "$here/jsonflat.awk" < "$baseline")"
case "$flat" in
  '!MALFORMED'*) echo "scope-check.sh: unreadable: $baseline: ${flat#!MALFORMED }" >&2; exit 3 ;;
esac
printf '%s\n' "$flat" | LC_ALL=C awk -F '\t' -v root="$source_root/" '
  $1 ~ /^languages\.[^.]+\.files\.[0-9]+$/ {
    f = $2
    if (index(f, root) == 1) f = substr(f, length(root) + 1)
    sub(/^\.\//, "", f); print f
  }' \
  | LC_ALL=C sort -u > "$work/scanned"
prune=()
for name in "${not_source[@]}"; do prune+=(-name "$name" -o); done
(cd "$repo" && find . \( "${prune[@]}" -false \) -prune -o -name '*.cs' -print) | sed 's#^\./##' | LC_ALL=C sort -u \
  > "$work/expected"

folders="$(sed -n 's#/.*##p; /^[^/]*$/p' "$work/expected" | sort -u | paste -sd' ' -)"
echo "scope-check: $(wc -l < "$work/expected" | tr -d ' ') first-party .cs files in the folders: $folders;" \
  "$(wc -l < "$work/scanned" | tr -d ' ') files in the database"
if [ ! -s "$work/scanned" ]; then
  echo "scope-check: FAILED: the database holds no file" >&2
  exit 1
fi
LC_ALL=C comm -23 "$work/expected" "$work/scanned" > "$work/missing"
if [ -s "$work/missing" ]; then
  echo "scope-check: FAILED: first-party files the scan did not read:" >&2
  cat "$work/missing" >&2
  exit 1
fi
echo "scope-check: every first-party .cs file is in the database"
