#!/usr/bin/env bash
# The second part of the harness self-test (step 1 of stage curl-dev, with harness-selftest.sh): the demo process
# (proc.sh: the owner of the exact address, readiness, a busy port), the snapshot check, the strict JSON walk
# (jsonwalk.awk), how a tool call is classified, a file that cannot be written, and the status of the suite. Each is
# planted with the fake curl and a fake /proc of selftest-lib.sh, and must be refused; every plant has a control that
# must pass.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/selftest-lib.sh
source "$here/selftest-lib.sh"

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

# kind_of <status> <body>: how a tools/call answer with that status and body is counted in tools-hit.tsv.
kind_of() {
  (
    fresh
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

t_owns_address
t_wait_ready
t_port_busy
t_snapshot
t_walker
t_kinds
t_write_file
t_suite_status
selftest_finish "plumbing self-test"
