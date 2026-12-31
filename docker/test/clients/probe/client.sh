#!/bin/sh
# APIL-243 probe, temporary. busybox only, so it installs nothing.
failed=0
pass() { echo "PASS $1"; }
fail() { echo "FAIL $*"; failed=1; }
base="http://$SERVER_HOST:8080"

if wget -q -T 10 -O /tmp/openapi.json "$base/openapi.json" && grep -q '"openapi"' /tmp/openapi.json; then
  pass openapi
else
  fail openapi "no document"
fi

ip route
if ip route | grep -q '^default'; then fail no-default-route "a default route exists"; else pass no-default-route; fi

if wget -q -T 5 -O /dev/null http://1.1.1.1/; then
  fail no-external-address "an address outside answered"
else
  pass no-external-address
fi

grep -E '^(CapEff|NoNewPrivs)' /proc/self/status
if grep -qE '^CapEff:[[:space:]]0+$' /proc/self/status; then pass no-capability; else fail no-capability "has some"; fi

env | sort

# planted: the demo has no item with this id
code="$(wget -S -q -T 10 -O /dev/null "$base/api/v1/items/00000000-0000-0000-0000-000000000000" 2>&1 |
  awk '/HTTP\// { print $2; exit }')"
if [ "$code" = 200 ]; then pass unknown-item; else fail unknown-item "the demo answered $code"; fi

exit "$failed"
