#!/usr/bin/env bash
# Stage-3 curl cases: R1 GET /api/v1/items, R2 GET /api/v1/items/{id}, R3 POST /api/v1/items, R4 PUT /api/v1/items/{id}
# (routes.txt). One function per case; each ends in the verdict of finish (lib.sh). Sourced by run-suite.sh.

expect_configured_header() {
  expect_header x-content-type-options nosniff
  [ "$(grep -ci '^x-content-type-options:' <<< "$HEADERS")" = 1 ] || fail "the header is not on exactly one line"
}

# --- R1 GET /api/v1/items ---------------------------------------------------------------------------------------------

r1_empty_list() {
  begin R1 P UC-002.S1 'GET /api/v1/items on a demo with no item answers 200 {"items":[]} as JSON'
  api GET /api/v1/items
  expect_status 200
  expect_body '{"items":[]}'
  expect_header content-type "$JSON_TYPE"
  finish
}

r1_list_orders_by_name() {
  begin R1 P UC-001.S1 'GET /api/v1/items lists the created items, ordered by name'
  seed_item bravo 2
  seed_item alpha 1
  local alpha="$SEED_ID"
  api GET /api/v1/items
  expect_status 200
  expect_has "{\"id\":\"$alpha\",\"name\":\"alpha\",\"quantity\":1,\"fields\":{}}"
  expect_has '"name":"bravo"'
  [[ "${BODY%%\"bravo\"*}" == *'"alpha"'* ]] || fail "alpha does not come before bravo: ${BODY:0:300}"
  finish
}

r1_configured_header() {
  begin R1 P UC-001.S1 'GET /api/v1/items carries the response header the demo configures, on one line'
  api GET /api/v1/items
  expect_status 200
  expect_configured_header
  finish
}

r1_verb_refused() {
  begin R1 N UC-001.AC1 'DELETE /api/v1/items is refused with 405 (Allow: GET, POST) and removes nothing'
  seed_item kept 1
  store_state
  local before="$STORE"
  api DELETE /api/v1/items -H "$TOKEN"
  expect_status 405
  expect_header allow 'GET, POST'
  expect_store_unchanged "$before"
  finish
}

r1_markup_is_inert() {
  begin R1 S UC-002.S1 'stored markup and SQL text come back as JSON text of an API, not as a page'
  seed_item '<script>alert(1)</script>' 1
  seed_item "x'; DROP TABLE items;--" 1
  api GET /api/v1/items
  expect_status 200
  expect_header content-type "$JSON_TYPE"
  expect_has 'alert(1)'
  expect_has '; DROP TABLE items;--'
  finish
}

r1_query_string_is_no_input() {
  begin R1 S UC-001.S1 'SQL text in the query string is no input of the list: the answer is the same without it'
  api GET /api/v1/items
  expect_status 200
  local plain="$BODY"
  api GET '/api/v1/items?name=%27%20OR%201%3D1--&limit=-1'
  expect_status 200
  [ "$BODY" = "$plain" ] || fail "the query string changed the answer: ${BODY:0:300}"
  finish
}

# --- R2 GET /api/v1/items/{id} ----------------------------------------------------------------------------------------

r2_read_item() {
  begin R2 P UC-002.S1 'GET /api/v1/items/{id} answers 200 with exactly the item that was created'
  seed_item bolts 3
  api GET "/api/v1/items/$SEED_ID"
  expect_status 200
  expect_body "{\"id\":\"$SEED_ID\",\"name\":\"bolts\",\"quantity\":3,\"fields\":{}}"
  expect_header content-type "$JSON_TYPE"
  finish
}

r2_unknown_id() {
  begin R2 N UC-002.S2 'GET /api/v1/items/{id} of an id nobody created answers 404 {"error":"Item not found"}'
  api GET "/api/v1/items/$NOT_AN_ITEM"
  expect_status 404
  expect_body '{"error":"Item not found"}'
  finish
}

r2_refusal_carries_the_configured_header() {
  begin R2 N UC-002.S2 'the 404 of an item nobody created carries the configured response header, on one line'
  api GET "/api/v1/items/$NOT_AN_ITEM"
  expect_status 404
  expect_configured_header
  finish
}

r2_deleted_looks_like_never_existed() {
  begin R2 S UC-002.S2 'a deleted item and an id that never existed answer the same 404 (no existence oracle)'
  seed_item gone 1
  local gone="$SEED_ID"
  send DELETE "/api/v1/items/$gone" -H "$TOKEN"
  [ "$STATUS" = 200 ] || fail "the item could not be deleted to begin with: $STATUS"
  api GET "/api/v1/items/$gone"
  expect_status 404
  local deleted="$STATUS $BODY"
  api GET "/api/v1/items/$NOT_AN_ITEM"
  expect_status 404
  [ "$deleted" = "$STATUS $BODY" ] || fail "deleted: $deleted; never existed: $STATUS $BODY"
  finish
}

r2_traversal_shaped_id() {
  begin R2 S UC-002.S2 'an id shaped like a path traversal is refused, leaks nothing, and the store is intact'
  store_state
  local before="$STORE"
  api GET '/api/v1/items/..%2f..%2f..%2fetc%2fpasswd'
  expect_not_success
  expect_no_trace
  expect_lacks 'root:'
  api GET '/api/v1/items/..%2fitems'
  expect_not_success
  expect_lacks '"items"'
  expect_store_unchanged "$before"
  finish
}

bad_id() {
  local verb="$1" id
  shift
  for id in id id/ 6850137070907324253; do
    api "$verb" "/api/v1/items/$id" "$@"
    expect_status 400
    expect_body "{\"error\":\"route parameter 'id' must be a valid guid\"}"
    expect_header content-type 'application/json'
    expect_no_trace
  done
}

r2_bad_id_carries_the_configured_header() {
  begin R2 N UC-002.S2 'the 400 of an id that is no GUID carries the configured response header, on one line'
  api GET /api/v1/items/id
  expect_status 400
  expect_configured_header
  finish
}

r2_id_that_is_no_guid() {
  begin R2 N UC-002.S2 'GET /api/v1/items/{id} of an id that is no GUID answers 400 naming the parameter'
  bad_id GET
  finish
}

# --- R3 POST /api/v1/items --------------------------------------------------------------------------------------------

r3_create_item() {
  begin R3 P UC-002.S1 'POST /api/v1/items creates an item: 200 with the item, which GET then reads back'
  post_body /api/v1/items application/json '{"name":"bolts","quantity":3}'
  expect_status 200
  expect_match '\{"id":"[0-9a-f-]{36}","name":"bolts","quantity":3,"fields":\{\}\}'
  local created="$BODY"
  readback "/api/v1/items/$(id_of "$created")"
  expect_body "$created"
  finish
}

r3_non_ascii_name_and_charset() {
  begin R3 P UC-003 'a non-ASCII name with a content type that carries a charset is accepted and reads back equal'
  post_body /api/v1/items 'application/json; charset=utf-8' '{"name":"héllo ✓ 日本","quantity":2}'
  expect_status 200
  local bs='\' escaped
  escaped="h${bs}u00E9llo ${bs}u2713 ${bs}u65E5${bs}u672C"
  [[ "$BODY" == *'héllo ✓ 日本'* || "$BODY" == *"$escaped"* ]] || fail "the name was changed: $BODY"
  asserted
  local created="$BODY"
  readback "/api/v1/items/$(id_of "$created")"
  expect_body "$created"
  finish
}

r3_blank_name() {
  begin R3 N UC-002.S2 'a blank name is refused with 400 {"error":"name is required"} and nothing is stored'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"","quantity":1}'
  expect_status 400
  expect_body '{"error":"name is required"}'
  expect_store_unchanged "$before"
  finish
}

r3_negative_quantity() {
  begin R3 N UC-002.S2 'a negative quantity is refused with 400 {"error":"quantity must not be negative"}'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"x","quantity":-1}'
  expect_status 400
  expect_body '{"error":"quantity must not be negative"}'
  expect_store_unchanged "$before"
  finish
}

r3_missing_quantity() {
  begin R3 N UC-002.S2 'a body without quantity, or with a null name, is refused 400 naming it, and nothing is stored'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"x"}'
  expect_status 400
  expect_body '{"error":"quantity is required"}'
  post_body /api/v1/items application/json '{"name":null,"quantity":1}'
  expect_status 400
  expect_body '{"error":"name must not be null"}'
  expect_store_unchanged "$before"
  finish
}

r3_not_json() {
  begin R3 N UC-003.S1 'a body that is not declared as JSON is refused with 400 {"error":"request body must be JSON"}'
  store_state
  local before="$STORE"
  post_body /api/v1/items text/plain '{"name":"x","quantity":1}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  expect_store_unchanged "$before"
  finish
}

r3_bad_body_carries_the_configured_header() {
  begin R3 N UC-003.S2 'the 400 of malformed JSON carries the configured response header, on one line'
  post_body /api/v1/items application/json '{bad'
  expect_status 400
  expect_configured_header
  finish
}

r3_malformed_json() {
  begin R3 N UC-003.S2 'malformed JSON and a wrong-typed member are refused with 400 {"error":"invalid JSON body"}'
  post_body /api/v1/items application/json '{bad'
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  post_body /api/v1/items application/json '{"name":5,"quantity":1}'
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  finish
}

r3_null_body() {
  begin R3 N UC-003.S3 'a JSON null body is refused with 400 {"error":"request body required"}'
  post_body /api/v1/items application/json 'null'
  expect_status 400
  expect_body '{"error":"request body required"}'
  finish
}

r3_non_scalar_field_value() {
  begin R3 N UC-013.S2 'a field value that is an array is refused with 400 before the action runs'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"tape","quantity":1,"fields":{"color":["red"]}}'
  expect_status 400
  expect_has "Non-scalar map value: 'fields.color'"
  expect_store_unchanged "$before"
  finish
}

r3_undeclared_field() {
  begin R3 N UC-013.S3 'a field nobody defined is refused with 400 and the item is not stored'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"tape","quantity":1,"fields":{"nope":1}}'
  expect_status 400
  expect_has 'fields.nope is not a defined field'
  expect_store_unchanged "$before"
  finish
}

r3_mass_assignment() {
  begin R3 S UC-003 'an id and an unknown member in the body are not assigned: the server makes the id'
  local wanted=11111111-1111-1111-1111-111111111111
  post_body /api/v1/items application/json "{\"id\":\"$wanted\",\"name\":\"m\",\"quantity\":1,\"isAdmin\":true}"
  expect_status 200
  expect_lacks "$wanted"
  expect_lacks isAdmin
  expect_match '\{"id":"[0-9a-f-]{36}","name":"m","quantity":1,"fields":\{\}\}'
  local created="$BODY"
  send GET "/api/v1/items/$wanted"
  [ "$STATUS" = 404 ] || fail "an item with the client's id exists: $STATUS"
  readback "/api/v1/items/$(id_of "$created")"
  expect_body "$created"
  finish
}

r3_sql_text_is_data() {
  begin R3 S UC-002.S1 'SQL text in a name is stored and answered as plain data'
  post_body /api/v1/items application/json "{\"name\":\"a'; DROP TABLE items;--\",\"quantity\":1}"
  expect_status 200
  expect_has '; DROP TABLE items;--'
  local created="$BODY"
  readback "/api/v1/items/$(id_of "$created")"
  expect_body "$created"
  [ "$(item_count)" -gt 0 ] || fail "the store is empty after the insert"
  finish
}

r3_quantity_boundary() {
  begin R3 S UC-003.S2 'the largest int is accepted and one more is refused as invalid JSON, nothing stored'
  post_body /api/v1/items application/json '{"name":"max","quantity":2147483647}'
  expect_status 200
  store_state
  local before="$STORE"
  post_body /api/v1/items application/json '{"name":"over","quantity":2147483648}'
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  expect_store_unchanged "$before"
  finish
}

r3_deep_nesting() {
  begin R3 S UC-003.S2 'a body nested 200 levels deep is refused as invalid JSON, and the store is intact'
  store_state
  local before="$STORE"
  { printf '{"name":"deep","quantity":1,"fields":'; nest 200 '{"a":' 1 '}'; printf '}'; } > "$WORK/deep.json"
  api POST /api/v1/items -H "$JSON" --data-binary "@$WORK/deep.json"
  expect_status 400
  expect_body '{"error":"invalid JSON body"}'
  expect_store_unchanged "$before"
  finish
}

r3_oversized_body() {
  begin R3 S UC-003 'a body of 31 MB is refused by the server limit (413) and nothing is stored'
  store_state
  local before="$STORE"
  { printf '{"name":"'; head -c 31000000 /dev/zero | tr '\0' a; printf '","quantity":1}'; } > "$WORK/big.json"
  api POST /api/v1/items -H "$JSON" --data-binary "@$WORK/big.json"
  expect_status 413
  expect_store_unchanged "$before"
  finish
}

r3_content_type_lookalikes() {
  begin R3 S UC-003.S1 'a content type that only looks like JSON, or none, is refused as not JSON'
  store_state
  local before="$STORE"
  post_body /api/v1/items application/jsonx '{"name":"x","quantity":1}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  api POST /api/v1/items -H 'content-type:' -d '{"name":"x","quantity":1}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  expect_store_unchanged "$before"
  finish
}

# --- R4 PUT /api/v1/items/{id} ----------------------------------------------------------------------------------------

r4_replace_item() {
  begin R4 P UC-002.S1 'PUT /api/v1/items/{id} replaces the item: 200 with the new values, kept by GET'
  seed_item before 1
  local id="$SEED_ID"
  put_body "/api/v1/items/$id" application/json '{"name":"after","quantity":9}'
  expect_status 200
  expect_body "{\"id\":\"$id\",\"name\":\"after\",\"quantity\":9,\"fields\":{}}"
  local replaced="$BODY"
  readback "/api/v1/items/$id"
  expect_body "$replaced"
  finish
}

r4_unknown_id() {
  begin R4 N UC-002.S2 'PUT of an id nobody created answers 404 {"error":"Item not found"} and creates nothing'
  store_state
  local before="$STORE"
  put_body "/api/v1/items/$NOT_AN_ITEM" application/json '{"name":"a","quantity":1}'
  expect_status 404
  expect_body '{"error":"Item not found"}'
  expect_store_unchanged "$before"
  finish
}

r4_id_that_is_no_guid() {
  begin R4 N UC-002.S2 'PUT of an id that is no GUID answers 400 and stores nothing'
  store_state
  local before="$STORE"
  bad_id PUT -H "$JSON" --data-binary '{"name":"x","quantity":1}'
  expect_store_unchanged "$before"
  finish
}

r4_refused_bodies() {
  begin R4 N UC-003.S1,UC-002.S2 'a non-JSON body and a blank name are refused with 400 and the item is unchanged'
  seed_item keep 4
  local id="$SEED_ID"
  put_body "/api/v1/items/$id" text/plain '{"name":"x","quantity":1}'
  expect_status 400
  expect_body '{"error":"request body must be JSON"}'
  put_body "/api/v1/items/$id" application/json '{"name":"","quantity":1}'
  expect_status 400
  expect_body '{"error":"name is required"}'
  readback "/api/v1/items/$id"
  expect_body "{\"id\":\"$id\",\"name\":\"keep\",\"quantity\":4,\"fields\":{}}"
  finish
}

r4_id_comes_from_the_path() {
  begin R4 S UC-003 'an id in the body does not move the item: the id of the path is kept'
  seed_item other 7
  local other="$SEED_ID"
  seed_item mine 1
  local id="$SEED_ID"
  put_body "/api/v1/items/$id" application/json "{\"id\":\"$other\",\"name\":\"mine\",\"quantity\":2}"
  expect_status 200
  expect_body "{\"id\":\"$id\",\"name\":\"mine\",\"quantity\":2,\"fields\":{}}"
  readback "/api/v1/items/$other"
  expect_body "{\"id\":\"$other\",\"name\":\"other\",\"quantity\":7,\"fields\":{}}"
  finish
}

r4_undeclared_field_changes_nothing() {
  begin R4 S UC-013.S3 'a field nobody defined is refused with 400 and the stored item is unchanged'
  seed_item stable 5
  local id="$SEED_ID"
  put_body "/api/v1/items/$id" application/json '{"name":"changed","quantity":6,"fields":{"nope":"x"}}'
  expect_status 400
  expect_has 'fields.nope is not a defined field'
  readback "/api/v1/items/$id"
  expect_body "{\"id\":\"$id\",\"name\":\"stable\",\"quantity\":5,\"fields\":{}}"
  finish
}

CASES_ITEMS=(
  r1_empty_list r1_list_orders_by_name r1_verb_refused r1_markup_is_inert r1_query_string_is_no_input
  r1_configured_header
  r2_read_item r2_unknown_id r2_refusal_carries_the_configured_header r2_deleted_looks_like_never_existed r2_traversal_shaped_id r2_id_that_is_no_guid
  r2_bad_id_carries_the_configured_header r3_bad_body_carries_the_configured_header
  r3_create_item r3_non_ascii_name_and_charset r3_blank_name r3_negative_quantity r3_not_json r3_malformed_json
  r3_missing_quantity r3_null_body r3_non_scalar_field_value r3_undeclared_field r3_mass_assignment r3_sql_text_is_data
  r3_quantity_boundary r3_deep_nesting r3_oversized_body r3_content_type_lookalikes
  r4_replace_item r4_unknown_id r4_id_that_is_no_guid r4_refused_bodies r4_id_comes_from_the_path r4_undeclared_field_changes_nothing
)
