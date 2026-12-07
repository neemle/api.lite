#!/usr/bin/env bash
# The second part of the harness self-test (step 1 of stage curl-dev, with harness-selftest.sh): the demo process
# (proc.sh: the owner of the exact address, readiness, a busy port), the snapshot check, the strict JSON walk
# (jsonwalk.awk), how a tool call is classified, a file that cannot be written, the documents the run keeps and the
# status of the suite. Each is planted with the fake curl and a fake /proc of selftest-lib.sh, and must be refused;
# every plant has a control that must pass. The plants of the third round (comment 1805914f of APIL-25) are named R3-nn.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/selftest-lib.sh
source "$here/selftest-lib.sh"
own_tmp

# proc_fixture <folder> <pid> <listener inode> <fd inode> <state> [local address hex]: a fake /proc with one socket
# on the demo's port that <pid> holds under the inode <fd inode>; the address is 127.0.0.1 unless given.
proc_fixture() {
  mkdir -p "$1/net" "$1/$2/fd"
  printf '%s\n' '  sl  local_address rem_address   st' > "$1/net/tcp"
  printf '   0: %s:%04X 00000000:0000 %s 00000000:00000000 00:00000000 00000000 1000 0 %s 1\n' \
    "${6:-0100007F}" "$(port_of "$BASE")" "$5" "$3" >> "$1/net/tcp"
  ln -sfn "socket:[$4]" "$1/$2/fd/3"
}

# owner <folder> [host]: owns_address of pid 4242 on the demo's address (or another host) in that fake /proc.
owner() {
  owns_address 4242 "${2:-$(host_of "$BASE")}" "$(port_of "$BASE")" "$1" && echo owner=yes || echo owner=no
}

t_owns_address() {
  local d
  d="$(mktemp -d)"
  proc_fixture "$d" 4242 111 111 0A
  verdict 'B03 the process that holds the listening socket owns the address' "$(owner "$d")" owner=yes
  proc_fixture "$d" 4242 111 999 0A
  verdict 'B03 a process that holds another socket does not own the address' "$(owner "$d")" owner=no
  proc_fixture "$d" 4242 111 111 01
  verdict 'B03 a socket that does not listen is no owner' "$(owner "$d")" owner=no
  proc_fixture "$d" 4242 111 111 0A 00000000
  verdict 'F25 a socket on 0.0.0.0 is not the address 127.0.0.1' "$(owner "$d")" owner=no
  proc_fixture "$d" 4242 111 111 0A 0200007F
  verdict 'F25 a socket on 127.0.0.2 is not the address 127.0.0.1' "$(owner "$d")" owner=no
  proc_fixture "$d" 4242 111 111 0A 0200007F
  verdict 'F25 the owner of 127.0.0.2 does own 127.0.0.2' "$(owner "$d" 127.0.0.2)" owner=yes
  verdict 'F25 a host that is no IPv4 address is never owned' "$(owner "$d" localhost)" owner=no
}

# ready <folder>: wait_ready for this very process (alive) within 2 s against that fake /proc.
ready() { wait_ready "$$" 2 "$1" > /dev/null && echo ready=yes || echo ready=no; }

t_wait_ready() {
  local d
  d="$(mktemp -d)"
  fresh
  proc_fixture "$d" "$$" 111 111 0A
  verdict 'control: an answering owner is ready' "$(ready "$d")" ready=yes
  proc_fixture "$d" "$$" 111 999 0A
  verdict 'B03 an answer from a process that is not the owner is not ready' "$(ready "$d")" ready=no
  proc_fixture "$d" "$$" 111 111 0A 00000000
  verdict 'F25 an owner of 0.0.0.0 only is not ready' "$(ready "$d")" ready=no
  proc_fixture "$d" "$$" 111 111 0A
  FAKE_STATUS=500
  verdict 'B04 an HTTP error is not ready' "$(ready "$d")" ready=no
  FAKE_STATUS=302
  verdict 'F26 a redirect is not ready' "$(ready "$d")" ready=no
  FAKE_STATUS=200
  FAKE_FAIL=1
  verdict 'a process that answers nothing is not ready' "$(ready "$d")" ready=no
  FAKE_FAIL=0
  FAKE_EXIT=18
  verdict 'R3-25 a transfer that broke off after the status 200 is not ready' "$(ready "$d")" ready=no
  FAKE_EXIT=0
  FAKE_ON_CURL="proc_fixture $d $$ 111 999 0A"
  verdict 'R3-26 an owner that lost the address while it answered is not ready' "$(ready "$d")" ready=no
  FAKE_ON_CURL=""
  proc_fixture "$d" "$$" 111 111 0A
  verdict 'R3-25 control: the transfer ends well and the owner stays' "$(ready "$d")" ready=yes
}

t_port_busy() {
  local out
  fresh
  FAKE_STATUS=404
  answers_http && out="busy=yes" || out="busy=no"
  verdict 'B03 any answer on the port, even a 404, means the port is taken' "$out" busy=yes
  FAKE_FAIL=1
  answers_http && out="busy=yes" || out="busy=no"
  verdict 'control: nothing answering means the port is free' "$out" busy=no
}

# snap <status> <body> <prefix>: require_snapshot on that answer.
snap() {
  STATUS="$1"
  BODY="$2"
  require_snapshot "$3" > /dev/null && echo snapshot=ok || echo snapshot=refused
}

t_snapshot() {
  verdict 'control: a 200 document is a snapshot' "$(snap 200 '{"openapi":"3.0.3"}' '{"openapi"')" snapshot=ok
  verdict 'B11 a 500 answer is no snapshot' "$(snap 500 '{"openapi":"3.0.3"}' '{"openapi"')" snapshot=refused
  verdict 'B11 a 200 answer of another shape is no snapshot' "$(snap 200 '{"error":"x"}' '{"openapi"')" snapshot=refused
  verdict 'B11 a 200 answer cut off is no snapshot' "$(snap 200 '{"openapi":"3.0.3"' '{"openapi"')" snapshot=refused
  verdict 'F10 a 200 answer with text after it is no snapshot' "$(snap 200 '{"openapi":"3.0.3"} x' '{"openapi"')" \
    snapshot=refused
}

t_walker() {
  local doc
  doc='{"paths":{"/a":{"delete":{"security":[{"bearer":[]}]},"get":{"security":[]}}}}'
  verdict 'F14 control: a bearer requirement is a secured operation' "$(walk_json secured "$doc")" 'DELETE /a'
  verdict 'F14 an empty security array secures nothing' "$(walk_json secured "$doc")" 'GET /a' absent
  doc='{"paths":{"/a":{"delete":{"security":[{"basic":[]}]}}}}'
  verdict 'F14 another scheme is not the bearer requirement' "$(walk_json secured "$doc")" 'DELETE /a' absent
  doc=$'{\n "paths" : {\n  "/a\\/b" : { "get" : { } }\n }\n}'
  verdict 'F15 formatted JSON and an escaped slash are read' "$(walk_json operations "$doc")" 'GET /a/b'
  verdict 'F10 text after the document is refused' "$(walk_json operations '{"paths":{}} x')" '!MALFORMED'
  verdict 'F10 a cut-off document is refused' "$(walk_json operations '{"paths":{"/a":{"get":{}}')" '!MALFORMED'
  verdict 'F10 a document that is not an object is refused' "$(walk_json operations '[1]')" '!MALFORMED'
  verdict 'F10 a trailing comma is refused' "$(walk_json operations '{"a":1,}')" '!MALFORMED'
  verdict 'F10 a missing comma is refused' "$(walk_json operations '{"a":1 "b":2}')" '!MALFORMED'
  verdict 'F10 a bad escape is refused' "$(walk_json operations '{"a":"\q"}')" '!MALFORMED'
  verdict 'F10 a number with a leading zero is refused' "$(walk_json operations '{"a":01}')" '!MALFORMED'
  doc='{"result":{"tools":[{"description":"name","name":"one"}]}}'
  verdict 'F11 control: the name of a tool is read, not its description' "$(walk_json tools "$doc")" one
  verdict 'F11 the description is not taken for a name' "$(walk_json tools "$doc")" name absent
  verdict 'F11 a tool name that is no string is refused' "$(walk_json tools '{"result":{"tools":[{"name":5}]}}')" \
    '!MALFORMED'
}

# r3_reader: what a reader that cannot read a document does (R3-13): awk fails, awk prints nothing, no scratch file.
reader_gives() {
  (
    fresh_owned
    "$1"
    STATUS=200
    BODY='{"openapi":"3.0.3"}'
    require_snapshot '{"openapi"' > /dev/null && echo snapshot=ok || echo snapshot=refused
  )
}
awk_fails() { awk() { return 3; }; }
awk_silent() { awk() { :; }; }
no_scratch() { mktemp() { return 1; }; }
reader_ok() { :; }

t_walker_r3() {
  local doc
  doc='{"jsonrpc":"2.0","id":1,"result":{"content":[]},"result.isError":true}'
  verdict 'R3-06 a literal dotted key cannot spell a member of result' "$(walk_json top "$doc")" '!MALFORMED'
  verdict 'R3-06 a dotted key inside result is refused' "$(walk_json top '{"result":{"a.b":1}}')" '!MALFORMED'
  verdict 'R3-06 a duplicate key is refused' "$(walk_json top '{"id":1,"id":2}')" '!MALFORMED'
  verdict 'R3-06 control: plain members are reported' "$(walk_json top '{"result":{"a":1}}')" 'result.a'
  verdict 'R3-09 a raw tab inside a string is refused' "$(walk_json top $'{"a":"x\ty"}')" '!MALFORMED'
  verdict 'R3-09 a byte that is no UTF-8 is refused' "$(walk_json top $'{"a":"\xff"}')" '!MALFORMED'
  verdict 'R3-09 control: UTF-8 text is read' "$(walk_json top '{"a":"é"}')" 'S:é'
  doc="{\"a\":$(printf '1%.0s' {1..50})}"
  verdict 'R3-10 a valid number of 50 digits is read' "$(walk_json top "$doc")" 'L:11111'
  doc="{\"a\":$(printf '1%.0s' {1..250})}"
  verdict 'R3-10 a number of 250 digits is refused by name' "$(walk_json top "$doc")" '!MALFORMED a number of 200'
  verdict 'R3-12 a key under paths that is no path is refused' \
    "$(walk_json operations '{"paths":{"x-ext":{"get":{}}}}')" '!MALFORMED a key under paths'
  verdict 'R3-12 control: a path is read' "$(walk_json operations '{"paths":{"/a":{"get":{}}}}')" 'GET /a'
}

t_walker_shape() {
  local doc
  verdict 'R3-11 control: an operation of an object path item' "$(walk_json operations '{"paths":{"/a":{"get":{}}}}')" \
    'GET /a'
  verdict 'R3-11 an array in place of a path item has no operation' \
    "$(walk_json operations '{"paths":{"/a":[{"get":{}}],"/b":{"put":{}}}}')" 'GET /a' absent
  verdict 'R3-11 the operation beside it is still read' \
    "$(walk_json operations '{"paths":{"/a":[{"get":{}}],"/b":{"put":{}}}}')" 'PUT /b'
  doc='{"result":{"tools":{"a":{"name":"decoy"}}}}'
  verdict 'R3-11 tools that is an object holds no tool' "$(walk_json tools "$doc")" 'decoy' absent
  verdict 'R3-11 control: tools that is an array holds tools' \
    "$(walk_json tools '{"result":{"tools":[{"name":"real"}]}}')" 'real'
  doc='{"paths":{"/a":{"delete":{"security":{"k":{"bearer":[]}}},"get":{"security":[{"bearer":[]}]}}}}'
  verdict 'R3-11 a security object is no security array' "$(walk_json secured "$doc")" 'DELETE /a' absent
  verdict 'R3-11 control: the security array beside it secures' "$(walk_json secured "$doc")" 'GET /a'
  verdict 'R3-11 an empty tool name is refused' "$(walk_json tools '{"result":{"tools":[{"name":""}]}}')" \
    '!MALFORMED a tool name is empty'
}

t_reader_fails() {
  verdict 'R3-13 control: a reader that works gives a snapshot' "$(reader_gives reader_ok)" snapshot=ok
  verdict 'R3-13 a reader that fails is no snapshot' "$(reader_gives awk_fails)" snapshot=refused
  verdict 'R3-13 a reader that prints nothing is no snapshot' "$(reader_gives awk_silent)" snapshot=refused
  verdict 'R3-13 no scratch file is no snapshot' "$(reader_gives no_scratch)" snapshot=refused
}

# kind_of <status> <body>: how a tools/call answer with that status and body is counted in tools-hit.tsv.
kind_of() {
  (
    fresh_owned
    FAKE_S["POST /mcp"]="$1"
    FAKE_B["POST /mcp"]="$2"
    begin R9 N UC-009.S2 kind
    tool_call 1 items.get '{}' > /dev/null
    echo "kind=$(cut -f2 "$RESULTS/tools-hit.tsv")"
  )
}

t_kinds() {
  verdict 'F28 an HTTP 401 with a plain error body is a refusal' "$(kind_of 401 '{"error":"Unauthorized"}')" kind=error
  verdict 'F28 an HTTP 500 with a page is a refusal' "$(kind_of 500 '<html>')" kind=error
  verdict 'F28 a redirect is neither accepted nor refused' "$(kind_of 302 '')" kind=invalid
  verdict 'F28 a 200 answer that is no JSON is neither accepted nor refused' "$(kind_of 200 'ok')" kind=invalid
  verdict 'F28 a 200 answer with no result is neither' "$(kind_of 200 '{"jsonrpc":"2.0","id":1}')" kind=invalid
  verdict 'F28 control: a result is an accepted call' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{"content":[]}}')" kind=ok
  verdict 'F28 isError is a refused call' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{"isError":true}}')" kind=error
  verdict 'F28 a JSON-RPC error is a refused call' "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"error":{"code":-1}}')" \
    kind=error
  verdict 'F28 isError text inside the content is no refusal' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{"content":[{"text":"isError true"}]}}')" kind=ok
  t_kinds_r3
}

t_kinds_r3() {
  verdict 'R3-07 an answer to another call is no tool answer' "$(kind_of 200 '{"jsonrpc":"2.0","id":9,"result":{}}')" \
    kind=invalid
  verdict 'R3-07 an error answer to another call is no tool answer' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":9,"error":{"code":-1}}')" kind=invalid
  verdict 'R3-07 a result beside an error is no tool answer' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{},"error":{"code":-1}}')" kind=invalid
  verdict 'R3-07 another JSON-RPC version is no tool answer' "$(kind_of 200 '{"jsonrpc":"1.0","id":1,"result":{}}')" \
    kind=invalid
  verdict 'R3-07 a result that is no object is no tool answer' "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":5}')" \
    kind=invalid
  verdict 'R3-07 an error that is no object is no tool answer' "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"error":5}')" \
    kind=invalid
  verdict 'R3-07 a dotted key cannot make a result a refusal' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{"content":[]},"result.isError":true}')" kind=invalid
  verdict 'R3-07 control: an error answer to this call is a refusal' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"error":{"code":-1}}')" kind=error
}

t_write_file() {
  local d out
  d="$(mktemp -d)"
  fresh
  printf '%s' stale > "$d/f"
  mkdir "$d/f.new"
  out="$(write_file "$d/f" fresh > /dev/null; echo "status=$? stale=$([ -e "$d/f" ] && echo yes || echo no)")"
  verdict 'F33 a write that fails reports failure' "$out" status=1
  verdict 'F33 a write that fails leaves no stale file to read' "$out" stale=no
  verdict 'F33 a write that fails is a run error' "$(write_file "$d/f" x)" 'RUN-ERROR cannot write'
  rmdir "$d/f.new"
  printf '%s' stale > "$d/f"
  out="$(write_file "$d/f" fresh; echo "status=$? content=$(cat "$d/f")")"
  verdict 'control: a write that works replaces the file' "$out" 'status=0 content=fresh'
}

# R3-27: a mv that reports success and moves nothing, or moves something else.
write_with() {
  (
    fresh_owned
    "$1"
    write_file "$2" fresh > /dev/null
    echo "status=$? content=$(cat "$2" 2> /dev/null || echo none)"
  )
}
mv_nothing() { mv() { return 0; }; }
mv_other() { mv() { printf wrong > "$3"; }; }
mv_works() { :; }

t_write_file_r3() {
  local d
  d="$(mktemp -d)"
  verdict 'R3-27 control: a write that works' "$(write_with mv_works "$d/a")" 'status=0 content=fresh'
  verdict 'R3-27 a mv that moves nothing is a failed write' "$(write_with mv_nothing "$d/b")" 'status=1 content=none'
  verdict 'R3-27 a mv that leaves other bytes is a failed write' "$(write_with mv_other "$d/c")" 'status=1'
}

# docs_result <setup function>: snapshot_documents against the fake demo; its status, what it printed and the file kept.
docs_result() {
  (
    fresh_owned
    FAKE_B["GET /openapi.json"]='{"openapi":"3.0.3","paths":{}}'
    FAKE_B["POST /mcp"]='{"jsonrpc":"2.0","id":1,"result":{"tools":[]}}'
    "$1"
    snapshot_documents
    echo "status=$? kept=$(cat "$RESULTS/openapi.json" 2> /dev/null || echo none)"
  ) 2>&1
}
docs_good() { :; }
docs_fields_unreadable() { FAKE_S["GET /api/v1/fields"]=500; }
docs_openapi_refused() { FAKE_S["GET /openapi.json"]=500; }
docs_tools_cut_off() { FAKE_B["POST /mcp"]='{"jsonrpc":"2.0","id":1,"result":{"tools":['; }
docs_unwritable() { mkdir -p "$RESULTS/openapi.json.new/x"; }

t_snapshot_documents() {
  verdict 'R3-04 control: the documents are kept as served' "$(docs_result docs_good)" \
    'status=0 kept={"openapi":"3.0.3","paths":{}}'
  verdict 'R3-04 a store that cannot be read while they are collected fails the run' \
    "$(docs_result docs_fields_unreadable)" 'status=1'
  verdict 'R3-04 and the failure is printed' "$(docs_result docs_fields_unreadable)" 'RUN-ERROR (outside a case)'
  verdict 'R3-04 a document that is refused fails the run' "$(docs_result docs_openapi_refused)" 'status=1'
  verdict 'R3-04 a tools/list answer that is cut off fails the run' "$(docs_result docs_tools_cut_off)" 'status=1'
  verdict 'R3-04 a file that cannot be written fails the run' "$(docs_result docs_unwritable)" 'status=1'
  verdict 'R3-04 and the write error is printed' "$(docs_result docs_unwritable)" 'RUN-ERROR cannot write'
}

suite_out() { suite_status "$1" && echo green || echo red; }

t_suite_status() {
  fresh
  FAILED_CASES=0
  RUN_ERRORS=0
  verdict 'control: nothing wrong is green' "$(suite_out 0)" green
  verdict 'F30 a coverage failure is red' "$(suite_out 1)" red
  RUN_ERRORS=1
  verdict 'F30 a run error is red' "$(suite_out 0)" red
  RUN_ERRORS=0
  FAILED_CASES=1
  verdict 'a failed case is red' "$(suite_out 0)" red
}

# The plants of round 4 of section 803 (comment c6845cd2 of APIL-25): A03 the owner of a socket is the process whose
# descriptor IS that socket, not one whose descriptor is a file with a name that spells it.
t_owns_r4() {
  local d
  d="$(mktemp -d)"
  proc_fixture "$d" 4242 111 111 0A
  : > "$d/regular-socket:[111]"
  ln -sfn "$d/regular-socket:[111]" "$d/4242/fd/3"
  verdict 'A03 a descriptor that is a regular file named like the socket is no owner' "$(owner "$d")" owner=no
  ln -sfn "xsocket:[111]" "$d/4242/fd/3"
  verdict 'A03 a descriptor with another scheme is no owner' "$(owner "$d")" owner=no
  ln -sfn "socket:[111]x" "$d/4242/fd/3"
  verdict 'A03 a descriptor with a longer target is no owner' "$(owner "$d")" owner=no
  ln -sfn "socket:[111]" "$d/4242/fd/4"
  verdict 'A03 control: one descriptor of several is the socket' "$(owner "$d")" owner=yes
  rm -rf "$d"
}

# A06: result.isError is true, false or absent; anything else (a string, a number, null) is no tool answer.
t_kinds_r4() {
  local want
  for want in '"true"' '1' 'null' '"false"' '[]'; do
    verdict "A06 isError $want is neither accepted nor refused" \
      "$(kind_of 200 "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"isError\":$want}}")" kind=invalid
  done
  verdict 'A06 control: isError false is an accepted call' \
    "$(kind_of 200 '{"jsonrpc":"2.0","id":1,"result":{"isError":false}}')" kind=ok
}

# A01: a key spelled with an escape is the key it spells. A07: every entry of result.tools is an object with a name.
# A11: the top-level items member counts once, whatever its first value was.
t_walker_r4() {
  local doc='{"jsonrpc":"2.0","id":1,"\u0069d":9,"result":{}}'
  verdict 'A01 an escaped spelling of id is the key id given twice' "$(walk_json top "$doc")" '!MALFORMED'
  verdict 'A01 and so is an escape in the middle of the key' "$(walk_json top '{"id":1,"i\u0064":9}')" '!MALFORMED'
  verdict 'A01 an escaped paths hides no operation' "$(walk_json operations '{"\u0070aths":{"/a":{"get":{}}}}')" \
    'GET /a'
  verdict 'A01 a key with an escape of a character beyond ASCII stays as written' \
    "$(walk_json top '{"\u00e9":1}')" '\u00e9'
  verdict 'A01 an escaped quote in a key is read as a quote' "$(walk_json top '{"a\"b":1}')" 'a"b'
  verdict 'A07 a tool that is an empty object is refused' \
    "$(walk_json tools '{"result":{"tools":[{"name":"one"},{}]}}')" '!MALFORMED'
  verdict 'A07 a tool with no name is refused' "$(walk_json tools '{"result":{"tools":[{"description":"d"}]}}')" \
    '!MALFORMED'
  verdict 'A07 a tool that is no object is refused' "$(walk_json tools '{"result":{"tools":[5]}}')" '!MALFORMED'
  verdict 'A07 control: every tool has a name' "$(walk_json tools '{"result":{"tools":[{"name":"a"},{"name":"b"}]}}')" b
  verdict 'A11 items null, then an array, is items given twice' \
    "$(counted '{"items":null,"items":[{"id":"a"}]}')" 'fails=1'
  verdict 'A11 an array, then null, is items given twice' "$(counted '{"items":[{"id":"a"}],"items":null}')" 'fails=1'
  verdict 'A11 an object, then an array, is items given twice' "$(counted '{"items":{},"items":[{"id":"a"}]}')" \
    'fails=1'
  verdict 'A11 control: items once, after other members, is counted' \
    "$(counted '{"x":null,"items":[{"id":"a"}]}')" 'count=1'
}

t_owns_address
t_wait_ready
t_port_busy
t_snapshot
t_walker
t_walker_r3
t_walker_shape
t_reader_fails
t_kinds
t_write_file
t_write_file_r3
t_snapshot_documents
t_suite_status
t_owns_r4
t_kinds_r4
t_walker_r4
selftest_finish "plumbing self-test"
