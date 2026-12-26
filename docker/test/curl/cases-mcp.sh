#!/usr/bin/env bash
# Stage-3 curl cases: R9 POST /mcp, the JSON-RPC endpoint MapApiLite serves, and its six tools (routes.txt, tools.txt).
# One function per case; each ends in the verdict of finish (lib.sh). Sourced by run-suite.sh after cases-documents.sh.

PING='{"jsonrpc":"2.0","id":1,"method":"ping"}'

# --- R9 positive ------------------------------------------------------------------------------------------------------

r9_initialize() {
  begin R9 P UC-008.S2 'initialize answers the protocol version, the tools capability and the server name and version'
  rpc 1 initialize '{}'
  expect_status 200
  expect_header content-type "$JSON_PLAIN"
  expect_has '"id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}'
  expect_has '"serverInfo":{"name":"apilite-demo","version":"0.1.0"}'
  finish
}

r9_ping_and_notification() {
  begin R9 P UC-008.S5 'ping answers an empty result; a message with no id is answered 202 with no body'
  rpc 2 ping '{}'
  expect_status 200
  expect_body '{"jsonrpc":"2.0","id":2,"result":{}}'
  api POST /mcp -H "$JSON" -H "$TOKEN" -d '{"jsonrpc":"2.0","method":"notifications/initialized"}'
  expect_status 202
  expect_body ''
  finish
}

r9_tools_list() {
  begin R9 P UC-008.S3 'tools/list lists the six tools and none of the REST-only actions'
  rpc 3 tools/list '{}'
  expect_status 200
  local tool
  while read -r tool; do
    case "$tool" in '#'* | '') continue ;; esac
    expect_has "\"name\":\"$tool\""
  done < "$SUITE_DIR/tools.txt"
  expect_has '"required":["name","quantity"]'
  expect_lacks items.replace
  expect_lacks items.remove
  expect_lacks fields.define
  finish
}

r9_items_create() {
  begin R9 P UC-009.S3 'items.create makes an item and answers its text; REST then reads it'
  tool_call 4 items.create '{"name":"bolts","quantity":3}'
  expect_tool_ok
  expect_match '.*"text":"bolts x3 \([0-9a-f-]{36}\)".*'
  local id
  id="$(sed -n 's/.*bolts x3 (\([0-9a-f-]*\)).*/\1/p' <<< "$BODY")"
  readback "/api/v1/items/$id"
  expect_has '"name":"bolts","quantity":3'
  finish
}

r9_items_get_and_list() {
  begin R9 P UC-009.S3 'items.get answers one item as text; items.list adds the structured count and names'
  seed_item rope 2
  tool_call 5 items.get "{\"id\":\"$SEED_ID\"}"
  expect_tool_ok
  expect_has "rope x2 ($SEED_ID)"
  local count
  count="$(item_count)"
  tool_call 6 items.list '{}'
  expect_tool_ok
  expect_has "\"structuredContent\":{\"count\":$count,\"names\":["
  expect_has '"rope"'
  finish
}

r9_items_inspect() {
  begin R9 P UC-019.S2 'items.inspect names an array and a number, the number as written (7.0)'
  tool_call 7 items.inspect '{"value":[true,"y"]}'
  expect_tool_ok
  expect_has 'Array: [true,'
  tool_call 8 items.inspect '{"value":7.0}'
  expect_tool_ok
  expect_has '"text":"Number: 7.0"'
  finish
}

r9_fields_round_trip() {
  begin R9 P UC-013.S4 'fields.list answers the defined fields; a value made over MCP reads back over REST'
  tool_call 9 fields.list '{}'
  expect_tool_ok
  expect_has 'active: flag'
  expect_has 'color: text'
  tool_call 10 items.create '{"name":"paint","quantity":1,"fields":{"color":"blue","weight":2.5}}'
  expect_tool_ok
  expect_has 'color=blue weight=2.5'
  readback /api/v1/items
  expect_has '"name":"paint","quantity":1,"fields":{"color":"blue","weight":2.5}'
  finish
}

# --- R9 negative ------------------------------------------------------------------------------------------------------

r9_json_rpc_refusals() {
  begin R9 N UC-008.S4 'not JSON is -32700, a non-object is -32600 and an unknown method is -32601'
  RPC_ID=null
  api POST /mcp -H "$JSON" -H "$TOKEN" -d 'not json'
  expect_rpc_error -32700
  api POST /mcp -H "$JSON" -H "$TOKEN" -d '[1]'
  expect_rpc_error -32600
  rpc 11 no/such/method '{}'
  expect_rpc_error -32601
  expect_has 'Method not found: no/such/method'
  finish
}

r9_configured_header() {
  begin R9 P UC-008.S5 'an MCP answer and a 202 carry the response header the demo configures, on one line each'
  rpc 2 ping '{}'
  expect_status 200
  expect_configured_header
  api POST /mcp -H "$JSON" -H "$TOKEN" -d '{"jsonrpc":"2.0","method":"notifications/initialized"}'
  expect_status 202
  expect_configured_header
  finish
}

r9_refusal_carries_the_configured_header() {
  begin R9 N UC-008.S1 'the 401 of a call without a token carries the configured response header, on one line'
  mcp_anonymous "$PING"
  expect_configured_header
  finish
}

r9_get_refused() {
  begin R9 N UC-008 'GET /mcp is refused with 405 (Allow: POST)'
  api GET /mcp -H "$TOKEN"
  expect_status 405
  expect_header allow POST
  finish
}

r9_call_without_name_or_with_unknown_tool() {
  begin R9 N UC-009.S1 'tools/call with no name is -32602; an undeclared tool is -32601'
  rpc 12 tools/call '{}'
  expect_rpc_error -32602
  rpc 13 tools/call '{"name":"no.such.tool","arguments":{}}'
  expect_rpc_error -32601
  expect_has 'Unknown MCP tool: no.such.tool'
  finish
}

# create_refused <arguments json>: items.create with these arguments is a tool error and stores nothing.
create_refused() {
  store_state
  local before="$STORE"
  tool_call 14 items.create "$1"
  expect_tool_error
  expect_store_unchanged "$before"
}

r9_create_refusals() {
  begin R9 N UC-009.S2 'a missing, an unknown, a doubled or a wrong-kind argument is a tool error, nothing stored'
  create_refused '{"name":"x"}'
  expect_has "Missing required argument for tool"
  create_refused '{"name":"x","quantity":1,"bogus":1}'
  expect_has "Unknown argument for tool"
  create_refused '{"name":"a","name":"b","quantity":1}'
  expect_has 'appear more than once'
  create_refused '{"name":"x","quantity":"many"}'
  finish
}

r9_masked_not_found() {
  begin R9 N UC-009.S4 'items.get of an unknown id is a tool error whose text is the tool mask, "Item not found"'
  tool_call 15 items.get "{\"id\":\"$NOT_AN_ITEM\"}"
  expect_tool_error
  expect_has '"text":"Item not found"'
  finish
}

r9_action_refusal_message() {
  begin R9 N UC-009.S5 'an Outcome.Invalid of the action comes back as the tool error with its own message'
  tool_call 16 items.create '{"name":"","quantity":1}'
  expect_tool_error
  expect_has 'name is required'
  finish
}

r9_tools_without_arguments_refuse_one() {
  begin R9 N UC-009.S2 'items.list and fields.list, which declare no argument, refuse one'
  tool_call 17 items.list '{"x":1}'
  expect_tool_error
  expect_has "Unknown argument for tool"
  tool_call 18 fields.list '{"x":1}'
  expect_tool_error
  finish
}

r9_inspect_needs_a_value() {
  begin R9 N UC-009.S2 'items.inspect without its value argument is a tool error'
  tool_call 19 items.inspect '{}'
  expect_tool_error
  expect_has "Missing required argument for tool"
  finish
}

r9_field_value_refusals() {
  begin R9 N UC-013.S1,UC-013.S3 'an array as a field value and a field nobody defined are tool errors, nothing stored'
  create_refused '{"name":"t","quantity":1,"fields":{"color":["red"]}}'
  expect_has "Non-scalar map value"
  expect_has "fields.color"
  create_refused '{"name":"t","quantity":1,"fields":{"nope":"x"}}'
  expect_has 'fields.nope is not a defined field'
  finish
}

# --- R9 security ------------------------------------------------------------------------------------------------------

# mcp_anonymous <json-rpc body>: without a token the answer is exactly 401 {"error":"Unauthorized"}.
mcp_anonymous() {
  api POST /mcp -H "$JSON" -d "$1"
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
}

r9_no_token() {
  begin R9 S UC-008.S1 'initialize, tools/list and every tool without a token are 401 with one body, nothing stored'
  store_state
  local before="$STORE" tool call
  call='{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"%s","arguments":{"name":"anon","quantity":1}}}'
  mcp_anonymous '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}'
  mcp_anonymous '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
  while read -r tool; do
    mcp_anonymous "$(printf "$call" "$tool")"
  done < <(grep -vE '^[[:space:]]*(#|$)' "$SUITE_DIR/tools.txt")
  expect_store_unchanged "$before"
  finish
}

# mcp_forged <header>: a ping with that Authorization header is 401.
mcp_forged() {
  api POST /mcp -H "$JSON" -H "$1" -d "$PING"
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
}

r9_forged_credentials() {
  begin R9 S UC-008.S1 'a wrong, differently cased, other-scheme, empty or doubled credential is 401 every time'
  mcp_forged 'authorization: Bearer wrong-token'
  mcp_forged 'authorization: Bearer DEMO-TOKEN'
  mcp_forged 'authorization: bearer demo-token'
  mcp_forged 'authorization: Basic ZGVtbzpkZW1v'
  mcp_forged 'authorization: Bearer'
  api POST /mcp -H "$JSON" -H "$TOKEN" -H "$TOKEN" -d "$PING"
  expect_status 401
  finish
}

r9_unknown_tool_name_is_text() {
  begin R9 S UC-009.S1 'a tool name made of markup is answered as JSON-RPC error text of an API, not as a page'
  rpc 20 tools/call '{"name":"<script>alert(1)</script>","arguments":{}}'
  expect_rpc_error -32601
  expect_header content-type "$JSON_PLAIN"
  expect_has 'alert(1)'
  finish
}

r9_arguments_cannot_set_server_fields() {
  begin R9 S UC-009.S2 'an id given as an argument is refused as unknown: the server makes the id'
  create_refused '{"id":"11111111-1111-1111-1111-111111111111","name":"a","quantity":1}'
  expect_has "Unknown argument for tool"
  finish
}

r9_list_refuses_injected_argument() {
  begin R9 S UC-009.S2 'items.list refuses an argument made of SQL text and returns no data'
  seed_item listed 1
  tool_call 21 items.list "{\"filter\":\"x' OR 1=1--\"}"
  expect_tool_error
  expect_has "Unknown argument for tool"
  expect_lacks '"names"'
  finish
}

r9_fields_list_refuses_injected_argument() {
  begin R9 S UC-009.S2 'fields.list refuses an argument made of SQL text and returns no field'
  tool_call 22 fields.list "{\"filter\":\"x' OR 1=1--\"}"
  expect_tool_error
  expect_has "Unknown argument for tool"
  expect_lacks 'color: text'
  finish
}

r9_get_masks_a_traversal_shaped_id() {
  begin R9 S UC-009.S4 'items.get of a path-shaped id says it is not a UUID, and leaks no file and no trace'
  tool_call 23 items.get '{"id":"../../etc/passwd"}'
  expect_tool_error
  expect_has '"text":"id must be a valid UUID"'
  expect_lacks 'passwd'
  expect_no_trace
  finish
}

r9_inspect_markup_value() {
  begin R9 S UC-019 'items.inspect answers markup in its value as JSON text of an API, not as a page'
  tool_call 24 items.inspect '{"value":{"a":"<script>x</script>"}}'
  expect_tool_ok
  expect_header content-type "$JSON_PLAIN"
  expect_has 'script'
  finish
}

# --- caller.token, and R12 GET /api/v1/caller: one [CurrentPat] action on both surfaces ------------------------------

r9_caller_token() {
  begin R9 P UC-031 'caller.token answers that the call came with no personal access token'
  tool_call 25 caller.token '{}'
  expect_tool_ok
  expect_has '"text":"token none"'
  finish
}

r9_caller_token_refuses_an_argument() {
  begin R9 N UC-031 'caller.token declares no argument and refuses one'
  tool_call 26 caller.token '{"x":1}'
  expect_tool_error
  expect_has "Unknown argument for tool"
  finish
}

r9_caller_token_is_not_an_argument() {
  begin R9 S UC-031 'a token sent as the argument pat is refused and not echoed'
  tool_call 27 caller.token '{"pat":"pat_demo-personal-access"}'
  expect_tool_error
  expect_lacks 'pat_demo'
  finish
}

r12_no_token_is_null() {
  begin R12 P UC-031 'GET /api/v1/caller answers 200 and names no token'
  api GET /api/v1/caller
  expect_status 200
  expect_body '{"token":"none"}'
  finish
}

r12_verb_refused() {
  begin R12 N UC-031 'POST /api/v1/caller is refused with 405 (Allow: GET)'
  api POST /api/v1/caller -H "$JSON" -d '{}'
  expect_status 405
  expect_header allow GET
  finish
}

r12_rest_hands_no_token() {
  begin R12 S UC-031 'a token in the header is handed to no REST parameter and is not echoed'
  api GET /api/v1/caller -H 'authorization: Bearer pat_demo-personal-access'
  expect_status 200
  expect_body '{"token":"none"}'
  finish
}

CASES_MCP=(
  r9_initialize r9_ping_and_notification r9_tools_list r9_items_create r9_items_get_and_list r9_items_inspect
  r9_fields_round_trip
  r9_json_rpc_refusals r9_get_refused r9_call_without_name_or_with_unknown_tool r9_create_refusals r9_masked_not_found
  r9_action_refusal_message r9_tools_without_arguments_refuse_one r9_inspect_needs_a_value r9_field_value_refusals
  r9_no_token r9_forged_credentials r9_unknown_tool_name_is_text r9_arguments_cannot_set_server_fields
  r9_list_refuses_injected_argument r9_fields_list_refuses_injected_argument r9_get_masks_a_traversal_shaped_id
  r9_inspect_markup_value r9_configured_header r9_refusal_carries_the_configured_header
  r9_caller_token r9_caller_token_refuses_an_argument r9_caller_token_is_not_an_argument
  r12_no_token_is_null r12_verb_refused r12_rest_hands_no_token
)
