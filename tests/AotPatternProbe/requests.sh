#!/usr/bin/env bash
# APIL-151: the requests of smoke.sh, run inside its client container. The last two rows are the value limit of
# [Pattern]: 1001 characters are refused although the expression matches them.
set -euo pipefail

readonly url=http://127.0.0.1:8080/api/v1/codes
readonly code_text='{"error":"Code is not in the expected format"}'
readonly reference_text='{"error":"Reference takes lower-case words joined by dashes"}'
failures=0

# row <name> <request body> <status> [<response body>]
row() {
  local answer status body verdict=ok
  answer="$(curl -sS --max-time 20 -H 'content-type: application/json' --data-binary "$2" -w '\n%{http_code}' "$url")"
  status="${answer##*$'\n'}"
  body="${answer%$'\n'*}"
  if [ "$status" != "$3" ] || { [ "$#" -eq 4 ] && [ "$body" != "$4" ]; }; then
    verdict=FAIL
    failures=$((failures + 1))
  fi
  if [ "${#body}" -gt 120 ]; then body="${body:0:60}... (${#body} characters)"; fi
  echo "$verdict [SEC][UC-025] $1: $status $body"
}

letters() { printf "%$1s" '' | tr ' ' a; }

curl -sS --max-time 5 --retry 30 --retry-delay 1 --retry-connrefused -o /dev/null http://127.0.0.1:8080/openapi.json

row matching '{"code":"ABC-1234","reference":"abc-def"}' 200
row default-text '{"code":"abc-12","reference":"abc-def"}' 400 "$code_text"
row custom-text '{"code":"ABC-1234","reference":"ABC 1"}' 400 "$reference_text"
row value-of-1000 "{\"code\":\"ABC-1234\",\"reference\":\"$(letters 1000)\"}" 200
row value-of-1001 "{\"code\":\"ABC-1234\",\"reference\":\"$(letters 1001)\"}" 400 "$reference_text"
echo "requests.sh: $failures failed"
[ "$failures" -eq 0 ]
