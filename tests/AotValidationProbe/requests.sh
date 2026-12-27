#!/usr/bin/env bash
# APIL-134: the calls of run.sh, made from a container on the network of the running image. Each row breaks one rule
# kind and expects the documented default text (docs/concepts.md), or the text the rule itself states.
set -euo pipefail

readonly url=http://127.0.0.1:8080/api/v1/validated/form
for _ in $(seq 1 30); do
  curl -s -o /dev/null --max-time 2 http://127.0.0.1:8080/openapi.json && break
  sleep 1
done
failures=0

# row <name> <request body> <status> [<error text>]
row() {
  local answer status body verdict=ok
  answer="$(curl -sS --max-time 20 -H 'content-type: application/json' --data-binary "$2" -w '\n%{http_code}' "$url")"
  status="${answer##*$'\n'}"
  body="${answer%$'\n'*}"
  if [ "$status" != "$3" ] || { [ "$#" -eq 4 ] && [ "$body" != "{\"error\":\"$4\"}" ]; }; then
    verdict=FAIL
    failures=$((failures + 1))
  fi
  echo "$verdict $1: $status $body"
}

# [MinLength] refuses a member that was not sent, and the validator stops at the first refusal in declaration order, so
# every body that is about another member also sends a "short" that passes.
row accepted '{"title":"t","short":"ss"}' 200
row required-own-text '{}' 400 'Give Title'
row required '{"title":"t","short":"ss","owner":{}}' 400 'Name is required'
row required-in-element '{"title":"t","short":"ss","lines":[{}]}' 400 'Sku is required'
row email '{"title":"t","mail":"nobody"}' 400 'Mail must be a valid email'
row url '{"title":"t","short":"ss","site":"x"}' 400 'Site must be a valid URL'
row min-length '{"title":"t","short":"a"}' 400 'Short must be at least 2 characters'
row max-length '{"title":"t","short":"ss","long":"abcd"}' 400 'Long must be at most 3 characters'
row minimum-exclusive '{"title":"t","short":"ss","count":0}' 400 'Count must be greater than 0'
row maximum '{"title":"t","short":"ss","count":11}' 400 'Count must be at most 10'
row pattern '{"title":"t","short":"ss","tag":"y"}' 400 'Tag is not in the expected format'
row one-of '{"title":"t","short":"ss","kind":"z"}' 400 'Kind must be one of: a, b'
row min-items '{"title":"t","short":"ss","items":[]}' 400 'Items must have at least 1 items'
row max-items '{"title":"t","short":"ss","items":["a","b","c"]}' 400 'Items must have at most 2 items'
row check '{"title":"t","short":"ss","number":3}' 400 'Number is not valid'
row check-own-text '{"title":"t","short":"ss","note":"a b"}' 400 'no spaces'
row optional-own-text '{"title":"t","short":"ss","nick":"a"}' 400 'nick is short'

echo "requests.sh: $failures failed"
[ "$failures" -eq 0 ]
