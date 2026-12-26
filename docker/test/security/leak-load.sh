#!/usr/bin/env bash
# The fixed load of the leak profile (stage leak, docs/testing.md "Leak profile"): one round of requests that every
# route of docker/test/curl/routes.txt takes part in, apart from the ones named in LEAK_LEFT_OUT_ROUTES, and that leaves
# the demo's store as it found it (what an iteration creates it deletes), so that a heap that grows under it grows
# because of the demo, not because the store grew. Sourced by docker/test/leak.sh and by the shell test; it runs nothing
# by itself. Needs BASE (the demo's url) and LEAK_BODY (a file for the answers).
#
#   leak_drive <iterations>     runs the round that many times; LEAK_REQUESTS and LEAK_MISMATCHES count the requests
#                               made
#                               and the answers whose status is not the one the round expects (a load that does not do
#                               what it says proves nothing, so one mismatch fails the stage)
#
# The statuses are those of the stage-3 cases (docker/test/curl/cases-*.sh): 200 for a request that is right, 400 for a
# malformed body, 401 for a call that needs the token and has none, 404 for an id nobody created.

# shellcheck disable=SC2034  # read by tests/shell/apil189-leak-gates.sh
# The routes of routes.txt the round drives, and the ones it leaves out and why: R6 (POST /api/v1/fields) defines a
# field
# that stays for the life of the demo, which would grow the store with every round.
readonly LEAK_DRIVEN_ROUTES="R1 R2 R3 R4 R5 R7 R8 R9 R10 R11 R12"
readonly LEAK_LEFT_OUT_ROUTES="R6"
readonly LEAK_JSON='content-type: application/json'
readonly LEAK_TOKEN='authorization: Bearer demo-token'
readonly LEAK_NO_ITEM=00000000-0000-0000-0000-000000000001
LEAK_REQUESTS=0
LEAK_MISMATCHES=0

# leak_call <status wanted> <method> <path> [curl arguments]: one request; the answer's body is left in $LEAK_BODY.
leak_call() {
  local want="$1" method="$2" path="$3" got
  shift 3
  LEAK_REQUESTS=$((LEAK_REQUESTS + 1))
  got="$(curl -s -o "$LEAK_BODY" -w '%{http_code}' --max-time 10 -X "$method" "$BASE$path" "$@")" || got=000
  if [ "$got" != "$want" ]; then
    LEAK_MISMATCHES=$((LEAK_MISMATCHES + 1))
    echo "leak-load: $method $path answered $got, not $want" >&2
  fi
}

# leak_item_id: the id in the last answer ("id":"<uuid>"), or an id no item has.
leak_item_id() {
  local id
  id="$(sed -n 's/.*"id":"\([0-9a-f-]\{36\}\)".*/\1/p' "$LEAK_BODY" | head -n 1)"
  printf '%s' "${id:-$LEAK_NO_ITEM}"
}

leak_items() {
  local id
  leak_call 200 POST /api/v1/items -H "$LEAK_JSON" -d '{"name":"leak","quantity":1}'
  id="$(leak_item_id)"
  leak_call 200 GET "/api/v1/items/$id"
  leak_call 200 PUT "/api/v1/items/$id" -H "$LEAK_JSON" -d '{"name":"leaked","quantity":2}'
  leak_call 200 GET /api/v1/items
  leak_call 200 DELETE "/api/v1/items/$id" -H "$LEAK_TOKEN"
  leak_call 404 GET "/api/v1/items/$id"
  leak_call 404 DELETE "/api/v1/items/$LEAK_NO_ITEM" -H "$LEAK_TOKEN"
  leak_call 401 DELETE "/api/v1/items/$LEAK_NO_ITEM"
  leak_call 400 POST /api/v1/items -H "$LEAK_JSON" -d '{bad'
  leak_call 200 POST /api/v1/items/inspect -H "$LEAK_JSON" -d '{"a":[1,2.50,"x"],"b":null}'
}

leak_documents() {
  leak_call 200 GET /api/v1/fields
  leak_call 200 GET /openapi.json
  leak_call 200 GET /openapi-fields.json
  leak_call 200 GET /api/v1/caller
}

leak_mcp() {
  leak_call 200 POST /mcp -H "$LEAK_JSON" -H "$LEAK_TOKEN" -d \
    '{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}'
  leak_call 200 POST /mcp -H "$LEAK_JSON" -H "$LEAK_TOKEN" \
    -d '{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"items.list","arguments":{}}}'
}

leak_drive() {
  local i
  for ((i = 0; i < $1; i++)); do
    leak_items
    leak_documents
    leak_mcp
  done
}
