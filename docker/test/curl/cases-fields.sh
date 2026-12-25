#!/usr/bin/env bash
# Stage-3 curl cases: R5 DELETE /api/v1/items/{id}, R6 POST /api/v1/fields, R7 GET /api/v1/fields,
# R10 POST /api/v1/items/inspect (routes.txt). One function per case; each ends in the verdict of finish (lib.sh).
# Sourced by run-suite.sh after cases-items.sh (R6 defines the fields R7 lists and R8 and R11 publish).

# --- R5 DELETE /api/v1/items/{id} -------------------------------------------------------------------------------------

r5_delete_with_token() {
  begin R5 P UC-004.S2 'DELETE /api/v1/items/{id} with the token answers 200 with the removed item, then GET is 404'
  seed_item doomed 2
  local id="$SEED_ID"
  api DELETE "/api/v1/items/$id" -H "$TOKEN"
  expect_status 200
  expect_body "{\"id\":\"$id\",\"name\":\"doomed\",\"quantity\":2,\"fields\":{}}"
  send GET "/api/v1/items/$id"
  [ "$STATUS" = 404 ] || fail "the item is still there after the delete: $STATUS"
  finish
}

r5_unknown_id_with_token() {
  begin R5 N UC-002.S2 'DELETE of an id nobody created, with the token, answers 404 {"error":"Item not found"}'
  api DELETE "/api/v1/items/$NOT_AN_ITEM" -H "$TOKEN"
  expect_status 404
  expect_body '{"error":"Item not found"}'
  finish
}

r5_id_that_is_no_guid() {
  begin R5 N UC-002.S2 'DELETE of an id that is no GUID, with the token, answers 400 and removes nothing'
  seed_item kept 1
  store_state
  local before="$STORE"
  bad_id DELETE -H "$TOKEN"
  expect_store_unchanged "$before"
  finish
}

r5_no_token_and_no_guid() {
  begin R5 S UC-004.S1 'with no token or a wrong one a bad id is 401: authentication comes before the id is read'
  api DELETE /api/v1/items/id
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
  ITEM=id
  r5_forged_credential 'authorization: Bearer wrong-token'
  finish
}

r5_no_token() {
  begin R5 S UC-004.S1 'DELETE without a token answers 401 {"error":"Unauthorized"} and the action does not run'
  seed_item kept 1
  local id="$SEED_ID"
  state_of "/api/v1/items/$id"
  local before="$STATE"
  api DELETE "/api/v1/items/$id"
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
  expect_state_unchanged "/api/v1/items/$id" "$before"
  finish
}

r5_unauthenticated_is_blind_to_the_id() {
  begin R5 S UC-004.S1 'without a token an unknown id is 401 as well, not 404: authentication comes first'
  store_state
  local before="$STORE"
  api DELETE "/api/v1/items/$NOT_AN_ITEM"
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
  expect_store_unchanged "$before"
  finish
}

# r5_forged_credential <header>: a DELETE with that Authorization header must be 401 and must not remove the item.
r5_forged_credential() {
  api DELETE "/api/v1/items/$ITEM" -H "$1"
  expect_status 401
  expect_body '{"error":"Unauthorized"}'
}

r5_forged_credentials() {
  begin R5 S UC-004.S1 'a wrong, differently cased, other-scheme, empty or doubled credential is 401 every time'
  seed_item guarded 1
  ITEM="$SEED_ID"
  state_of "/api/v1/items/$ITEM"
  local before="$STATE"
  r5_forged_credential 'authorization: Bearer wrong-token'
  r5_forged_credential 'authorization: Bearer DEMO-TOKEN'
  r5_forged_credential 'authorization: bearer demo-token'
  r5_forged_credential 'authorization: Basic ZGVtbzpkZW1v'
  r5_forged_credential 'authorization: Bearer'
  api DELETE "/api/v1/items/$ITEM" -H "$TOKEN" -H "$TOKEN"
  expect_status 401
  expect_state_unchanged "/api/v1/items/$ITEM" "$before"
  finish
}

# --- R6 POST /api/v1/fields -------------------------------------------------------------------------------------------

r6_define_fields() {
  begin R6 P UC-013.S4 'POST /api/v1/fields defines a field: 200 with its key and kind (text, number, flag)'
  post_body /api/v1/fields application/json '{"key":"color","kind":"text"}'
  expect_status 200
  expect_body '{"key":"color","kind":"text"}'
  post_body /api/v1/fields application/json '{"key":"weight","kind":"number"}'
  expect_status 200
  expect_body '{"key":"weight","kind":"number"}'
  post_body /api/v1/fields application/json '{"key":"active","kind":"flag"}'
  expect_status 200
  expect_body '{"key":"active","kind":"flag"}'
  finish
}

r6_duplicate_key() {
  begin R6 N UC-002.S2 'defining a key twice is refused with 400 {"error":"color is already defined"}'
  post_body /api/v1/fields application/json '{"key":"color","kind":"text"}'
  expect_status 400
  expect_body '{"error":"color is already defined"}'
  finish
}

r6_bad_key_and_kind() {
  begin R6 N UC-002.S2 'a key with a space and a kind that is not text, number or flag are refused with 400'
  post_body /api/v1/fields application/json '{"key":"a b","kind":"text"}'
  expect_status 400
  expect_body '{"error":"key must be letters and digits"}'
  post_body /api/v1/fields application/json '{"key":"fine","kind":"date"}'
  expect_status 400
  expect_body '{"error":"kind must be one of: text, number, flag"}'
  finish
}

r6_refused_bodies() {
  begin R6 N UC-003.S1,UC-003.S2,UC-003.S3 'a non-JSON, a malformed and a null body are refused with 400'
  post_body /api/v1/fields text/plain '{"key":"k","kind":"text"}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  post_body /api/v1/fields application/json '{bad'
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  post_body /api/v1/fields application/json 'null'
  expect_status 400
  expect_body '{"error":"request body required"}'
  finish
}

# r6_hostile_key <key>: defining a field of that key must be refused as not letters and digits.
r6_hostile_key() {
  post_body /api/v1/fields application/json "{\"key\":$1,\"kind\":\"text\"}"
  expect_status 400
  expect_body '{"error":"key must be letters and digits"}'
}

r6_hostile_keys() {
  begin R6 S UC-013.S3 'path, markup, SQL, quote, non-ASCII and 3000-character keys are refused, none is defined'
  state_of /api/v1/fields
  local before="$STATE"
  r6_hostile_key '"../etc/passwd"'
  r6_hostile_key '"<b>"'
  r6_hostile_key "\"x'--\""
  r6_hostile_key '"a\"b"'
  r6_hostile_key '"é"'
  r6_hostile_key "\"$(head -c 3000 /dev/zero | tr '\0' a)!\""
  expect_state_unchanged /api/v1/fields "$before"
  finish
}

# --- R7 GET /api/v1/fields --------------------------------------------------------------------------------------------

r7_list_fields() {
  begin R7 P UC-013.S4 'GET /api/v1/fields lists the defined fields ordered by key'
  api GET /api/v1/fields
  expect_status 200
  expect_body '{"fields":[{"key":"active","kind":"flag"},{"key":"color","kind":"text"},'\
'{"key":"weight","kind":"number"}]}'
  expect_header content-type "$JSON_TYPE"
  finish
}

r7_verb_refused() {
  begin R7 N UC-001.AC1 'PUT /api/v1/fields is refused with 405 (Allow: GET, POST)'
  api PUT /api/v1/fields -H "$JSON" -d '{"key":"k","kind":"text"}'
  expect_status 405
  expect_header allow 'GET, POST'
  finish
}

r7_refused_keys_are_not_listed() {
  begin R7 S UC-013.S3 'a key refused at definition never shows in the list, which stays three fields'
  api GET /api/v1/fields
  expect_status 200
  expect_lacks '<b>'
  expect_lacks 'passwd'
  [ "$(grep -o '"key":' <<< "$BODY" | wc -l | tr -d ' ')" = 3 ] || fail "the list is not three fields: $BODY"
  finish
}

# --- R10 POST /api/v1/items/inspect -----------------------------------------------------------------------------------

r10_inspect_object() {
  begin R10 P UC-019.S1 'POST /api/v1/items/inspect names an object and writes it back as read, 2.50 kept'
  post_body /api/v1/items/inspect application/json '{"a":[1,2.50,"x"],"b":null}'
  expect_status 200
  expect_body '{"kind":"Object","value":{"a":[1,2.50,"x"],"b":null}}'
  finish
}

r10_inspect_array_and_number() {
  begin R10 P UC-019.S1 'an array and a number are named too, and written back as read'
  post_body /api/v1/items/inspect application/json '[1,2.50]'
  expect_status 200
  expect_body '{"kind":"Array","value":[1,2.50]}'
  post_body /api/v1/items/inspect application/json '5'
  expect_status 200
  expect_body '{"kind":"Number","value":5}'
  finish
}

r10_null_is_a_value() {
  begin R10 P UC-019 'a JSON null body is a value of kind Null, 200 (null body correction pending in UC-019)'
  post_body /api/v1/items/inspect application/json 'null'
  expect_status 200
  expect_body '{"kind":"Null","value":null}'
  finish
}

r10_not_json_and_malformed() {
  begin R10 N UC-003.S1,UC-003.S2 'a non-JSON body and a truncated one are refused with 400'
  post_body /api/v1/items/inspect text/plain '{"a":1}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  post_body /api/v1/items/inspect application/json '[1,'
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  finish
}

r10_deep_nesting() {
  begin R10 S UC-003.S2 'an array nested 5000 levels deep is refused as invalid JSON, and the demo still answers'
  store_state
  local before="$STORE"
  { printf '{"a":'; nest 5000 '[' '' ']'; printf '}'; } > "$WORK/deep-array.json"
  api POST /api/v1/items/inspect -H "$JSON" --data-binary "@$WORK/deep-array.json"
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  expect_store_unchanged "$before"
  finish
}

r10_markup_is_inert() {
  begin R10 S UC-019 'markup in the value comes back as JSON text of an API, not as a page'
  post_body /api/v1/items/inspect application/json '{"a":"<script>x</script>"}'
  expect_status 200
  expect_header content-type "$JSON_TYPE"
  expect_has '"kind":"Object"'
  expect_has 'script'
  finish
}

CASES_FIELDS=(
  r5_delete_with_token r5_unknown_id_with_token r5_no_token r5_unauthenticated_is_blind_to_the_id r5_forged_credentials
  r5_id_that_is_no_guid r5_no_token_and_no_guid
  r6_define_fields r6_duplicate_key r6_bad_key_and_kind r6_refused_bodies r6_hostile_keys
  r7_list_fields r7_verb_refused r7_refused_keys_are_not_listed
  r10_inspect_object r10_inspect_array_and_number r10_null_is_a_value r10_not_json_and_malformed r10_deep_nesting
  r10_markup_is_inert
)
