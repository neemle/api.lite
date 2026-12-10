#!/usr/bin/env bash
# The gate over the report of one OWASP ZAP API scan (stage dast, docs/testing.md "DAST"). A pure script: it reads the
# files it is given, prints and decides; it starts no tool. The report is read by jsonflat.awk, never by a text search.
#
#   zap-gate.sh alerts <report.json>     one line per alert: risk code, plugin id, name, instances (tab separated)
#   zap-gate.sh info <report.json>       the tool and its version
#   zap-gate.sh urls <zap.log>           the number of URLs ZAP says it took from the API definition ("Total of N URLs")
#   zap-gate.sh gate <report.json> <zap.log> <least URLs>
#                                        the alerts, then exit 1 when an alert is at the severity floor (risk code 3,
#                                        High) or ZAP took fewer URLs than <least URLs> (a scan of an empty or wrong
#                                        definition is not a scan), 0 otherwise
# A report with no site (nothing was scanned), a log with no URL count and a file that is not what it should be are
# refused as unreadable (exit 3), never read as a scan that found nothing. Exit status: 0 passed, 1 refused by the gate,
# 2 usage, 3 unreadable file.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly here

usage() {
  echo "usage: zap-gate.sh <alerts <report>|info <report>|urls <log>|gate <report> <log> <least URLs>>" >&2
  exit 2
}

unreadable() {
  echo "zap-gate.sh: unreadable: $*" >&2
  exit 3
}

# flat <report>: the flattened report; a report that is missing, not JSON, or without a scanned site is refused.
flat() {
  local out
  [ -f "$1" ] || unreadable "no such file: $1"
  out="$(LC_ALL=C awk -f "$here/jsonflat.awk" < "$1")" || unreadable "$1 could not be read"
  case "$out" in
    '!MALFORMED'*) unreadable "$1: ${out#!MALFORMED }" ;;
  esac
  # grep reads all of its input (no -q): a grep that quits at the first match would break the pipe under pipefail
  printf '%s\n' "$out" | grep -c '^site\.0\.@name'"$(printf '\t')" > /dev/null || unreadable "$1 names no scanned site"
  printf '%s\n' "$out"
}

alerts_of() {
  flat "$1" | LC_ALL=C awk -F '\t' '
    match($1, /^site\.[0-9]+\.alerts\.[0-9]+/) {
      k = substr($1, 1, RLENGTH); rest = substr($1, RLENGTH + 2)
      if (rest == "riskcode") { risk[k] = $2; order[++n] = k }
      if (rest == "pluginid") plugin[k] = $2
      if (rest == "alert") name[k] = $2
      if (rest == "count") count[k] = $2
    }
    END {
      for (i = 1; i <= n; i++) {
        k = order[i]
        print risk[k] "\t" plugin[k] "\t" name[k] "\t" count[k]
      }
    }'
}

info_of() {
  flat "$1" | LC_ALL=C awk -F '\t' '
    $1 == "@programName" { print "tool\t" $2 }
    $1 == "@version" { print "version\t" $2 }'
}

urls_of() {
  local n
  [ -f "$1" ] || unreadable "no such file: $1"
  n="$(sed -n 's/.*Total of \([0-9][0-9]*\) URLs.*/\1/p' "$1" | tail -n 1)"
  [ -n "$n" ] || unreadable "$1 has no line 'Total of N URLs'"
  printf '%s\n' "$n"
}

gate() {
  local found high urls least="$3"
  case "$least" in '' | *[!0-9]*) usage ;; esac
  urls="$(urls_of "$2")"
  found="$(alerts_of "$1")"
  [ -z "$found" ] || printf '%s\n' "$found"
  high="$(printf '%s\n' "$found" | LC_ALL=C awk -F '\t' '$1 == "3"' | wc -l | tr -d ' ')"
  echo "zap-gate: $(printf '%s\n' "$found" | grep -c . || true) alert(s), $high High (risk code 3);" \
    "ZAP took $urls URLs" \
    "(at least $least required)"
  if [ "$urls" -lt "$least" ]; then
    echo "zap-gate: FAILED: ZAP took $urls URLs from the API definition, fewer than the $least it must" >&2
    exit 1
  fi
  [ "$high" -eq 0 ] || { echo "zap-gate: FAILED: an alert is at the severity floor (High)" >&2; exit 1; }
}

case "${1:-}:$#" in
  alerts:2) alerts_of "$2" ;;
  info:2) info_of "$2" ;;
  urls:2) urls_of "$2" ;;
  gate:4) gate "$2" "$3" "$4" ;;
  *) usage ;;
esac
