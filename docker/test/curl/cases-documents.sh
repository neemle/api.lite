#!/usr/bin/env bash
# Stage-3 curl cases: R8 GET /openapi.json (served by MapApiLite) and R11 GET /openapi-fields.json (the demo's own
# route) (routes.txt). One function per case; each ends in the verdict of finish (lib.sh). Sourced by run-suite.sh
# after cases-fields.sh: the fields they publish or must not publish are defined by then.

# The served document before any case ran: run-suite.sh sets it to the file it kept (snapshot_documents).
OPENAPI_BEFORE=""

# --- R8 GET /openapi.json ---------------------------------------------------------------------------------------------

r8_document_lists_every_route() {
  begin R8 P UC-007.S1 'GET /openapi.json serves the 3.0.3 document with every generated route and schema'
  api GET /openapi.json
  expect_status 200
  expect_header content-type "$JSON_PLAIN"
  expect_has '{"openapi":"3.0.3","info":{"title":"api.lite demo","version":"0.1.0"},"paths":{'
  local path
  for path in /api/v1/items '/api/v1/items/{id}' /api/v1/items/inspect /api/v1/fields /api/v1/caller; do
    expect_has "\"$path\":{"
  done
  expect_has '"description":"item id"'
  expect_has '"NewItem":{"type":"object"'
  finish
}

r8_configured_map_container() {
  begin R8 P UC-012.S1 'the fields container of NewItem is one object of scalars with no key listed'
  api GET /openapi.json
  expect_status 200
  expect_has '"fields":{"type":"object","additionalProperties":{"type":["string","number","boolean","null"]}'
  finish
}

r8_document_is_static() {
  begin R8 P UC-020.S4 'the served document has the same bytes after fields were defined as before'
  api GET /openapi.json
  expect_status 200
  asserted
  cmp -s "$BODY_FILE" "$OPENAPI_BEFORE" || fail "the document changed after fields were defined"
  finish
}

r8_configured_header() {
  begin R8 P UC-007.S1 'GET /openapi.json carries the response header the demo configures, on one line'
  api GET /openapi.json
  expect_status 200
  expect_configured_header
  finish
}

r8_verb_and_path_refused() {
  begin R8 N UC-001.AC1 'POST /openapi.json is refused with 405 (Allow: GET); a path next to it is 404'
  api POST /openapi.json -H "$JSON" -d '{}'
  expect_status 405
  expect_header allow GET
  api GET /openapi.jsonx
  expect_status 404
  finish
}

r8_field_keys_are_not_listed() {
  begin R8 S UC-012.S1 'run-time field keys, once defined, never appear in the generated document'
  api GET /openapi.json
  expect_status 200
  expect_lacks '"color"'
  expect_lacks '"weight"'
  expect_lacks '"active"'
  finish
}

r8_bearer_only_where_needed() {
  begin R8 S UC-007.S1 'only the [Authorize] DELETE declares the bearer requirement, and it declares it once'
  api GET /openapi.json
  expect_status 200
  asserted
  local secured
  secured="$(walk_json secured "$BODY")"
  [ "$secured" = 'DELETE /api/v1/items/{id}' ] || fail "the operations that declare security are: $secured"
  expect_has '"security":[{"bearer":[]}]'
  finish
}

# --- R11 GET /openapi-fields.json -------------------------------------------------------------------------------------

r11_expanded_document() {
  begin R11 P UC-020.S1 'GET /openapi-fields.json lists the defined fields as the variant of NewItem.fields'
  api GET /openapi-fields.json
  expect_status 200
  expect_header content-type "$JSON_PLAIN"
  expect_has '"anyOf":[{"title":"Item","type":"object","properties":{"active":{"type":"boolean"'
  expect_has '"color":{"type":"string"'
  expect_has '"weight":{"type":"number"'
  finish
}

r11_verb_refused() {
  begin R11 N UC-001.AC1 'POST /openapi-fields.json is refused with 405 (Allow: GET)'
  api POST /openapi-fields.json -H "$JSON" -d '{}'
  expect_status 405
  expect_header allow GET
  finish
}

r11_hostile_key_never_reaches_the_document() {
  begin R11 S UC-020.S1 'a key that tries to break out of the document is refused and is not in it'
  api POST /api/v1/fields -H "$JSON" -d '{"key":"x\",\"evil\":\"y","kind":"text"}'
  expect_status 400
  api GET /openapi-fields.json
  expect_status 200
  expect_lacks evil
  expect_has '"openapi":"3.0.3"'
  finish
}

CASES_DOCUMENTS=(
  r8_document_lists_every_route r8_configured_map_container r8_document_is_static r8_verb_and_path_refused
  r8_field_keys_are_not_listed r8_bearer_only_where_needed r8_configured_header
  r11_expanded_document r11_verb_refused r11_hostile_key_never_reaches_the_document
)
