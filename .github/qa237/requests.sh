#!/usr/bin/env bash
# Runs in a client container that shares the demo's network namespace.
set -uo pipefail
base=http://127.0.0.1:8080
fail=0
for _ in $(seq 1 60); do curl -sf "$base/openapi.json" > /dev/null && break; sleep 1; done

rest() { curl -s -o /tmp/rest.body -D /tmp/rest.head -w '%{http_code}' "${@:2}" "$base/api/v1/qa/$1" > /tmp/rest.code; }
call() { curl -s -o /tmp/call.body -D /tmp/call.head "${@:2}" "$base/qa/call/$1"; }
header() { grep -i "^$2:" "$1" | tail -1 | cut -d' ' -f2- | tr -d '\r\n'; }
status() { header /tmp/call.head X-Qa-Status; }
scope() { header /tmp/call.head X-Qa-Scope; }
check() {
  if [ "$2" = "$3" ]; then echo "ok   $1: $3"; else echo "FAIL $1: expected [$2] got [$3]"; fail=1; fi
}

for name in plain made; do
  rest "$name"; call "$name"
  echo "REST $name $(cat /tmp/rest.code) $(cat /tmp/rest.body)"
  echo "CALL $name $(status) $(cat /tmp/call.body)"
  check "$name status" Ok "$(status)"
  if cmp -s /tmp/rest.body /tmp/call.body; then echo "ok   $name bytes equal ($(wc -c < /tmp/rest.body))"
  else echo "FAIL $name bytes differ"; fail=1; fi
done
rest made; check "REST made code" 201 "$(cat /tmp/rest.code)"

rest dup; call dup
check "REST dup code" 409 "$(cat /tmp/rest.code)"
check "call dup status" Conflict "$(status)"
check "dup text" "$(cat /tmp/rest.body)" "{\"error\":\"$(cat /tmp/call.body)\"}"

rest mine; call mine
check "REST mine anonymous" 401 "$(cat /tmp/rest.code)"
check "call mine anonymous status" Unauthenticated "$(status)"
check "call mine anonymous text" Unauthorized "$(cat /tmp/call.body)"
check "call mine anonymous scope" "" "$(scope)"
rest mine -H 'Authorization: Bearer demo-token'; call mine -H 'Authorization: Bearer demo-token'
check "REST mine" 200 "$(cat /tmp/rest.code)"
check "call mine" Ok "$(status)"
check "call mine scope order" "enter 7d1f4c2a-0b9e-4e55-9a51-3c2f6b8d1e01,controller,action,exit" "$(scope)"

rest missing; check "REST missing" 404 "$(cat /tmp/rest.code)"; call missing
check "call missing status" NotFound "$(status)"
check "call missing text" "No such thing" "$(cat /tmp/call.body)"
rest denied; check "REST denied" 403 "$(cat /tmp/rest.code)"; call denied
check "call denied status" NotFound "$(status)"
check "call denied text" "No such thing" "$(cat /tmp/call.body)"

call token; check "token live" '"live"' "$(cat /tmp/call.body)"
call 'token?cancelled=1'; check "token is the call token" '"cancelled"' "$(cat /tmp/call.body)"

curl -s -X POST "$base/mcp" -H 'Content-Type: application/json' -H 'Accept: application/json, text/event-stream' \
  -H 'Authorization: Bearer demo-token' \
  -d '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"qa.denied","arguments":{}}}' > /tmp/mcp.body
echo "MCP qa.denied $(cat /tmp/mcp.body)"
grep -q 'No such thing' /tmp/mcp.body && echo "ok   MCP masks the same text" || { echo "FAIL MCP mask"; fail=1; }

exit "$fail"
