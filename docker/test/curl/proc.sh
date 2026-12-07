#!/usr/bin/env bash
# The demo process of the stage-3 curl suite (docs/testing.md, "The curl suite"): start it, know that it is the process
# that answers, stop it. Sourced by run-suite.sh and the self-tests (which give these functions a fake curl and a
# fake /proc); it runs nothing by itself. Needs lib.sh (BASE).

# port_of <base url>: the port in the url. host_of <base url>: its host.
port_of() {
  local hostport="${1#*://}"
  echo "${hostport##*:}"
}

host_of() {
  local hostport="${1#*://}"
  echo "${hostport%:*}"
}

# hex_of_ipv4 <a.b.c.d>: the address as /proc/net/tcp writes it (little-endian hex); fails for anything else.
hex_of_ipv4() {
  local a b c d
  [[ "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]] || return 1
  IFS=. read -r a b c d <<< "$1"
  printf '%02X%02X%02X%02X' "$d" "$c" "$b" "$a"
}

# holds_socket <proc folder> <pid> <inode>: one of the descriptors of the process IS the socket with that inode, that is
# the target of the link is exactly socket:[<inode>] (a file whose name only contains that text is not a socket).
holds_socket() {
  local link
  for link in "$1/$2/fd"/*; do
    [ "$(readlink "$link" 2> /dev/null)" != "socket:[$3]" ] || return 0
  done
  return 1
}

# owns_address <pid> <ipv4 host> <port> <proc folder>: every listening TCP socket bound to exactly that address and
# port belongs to the process <pid>, and there is at least one. It reads <proc>/net/tcp for the inodes of the listening
# sockets on that address (so a socket on 0.0.0.0 or on another loopback address does not count, and a second listener
# of another process on the same address refuses) and <proc>/<pid>/fd for the sockets the process holds.
owns_address() {
  local pid="$1" hex inode found=0
  hex="$(hex_of_ipv4 "$2")" || return 1
  hex="$hex:$(printf '%04X' "$3")"
  for inode in $(awk -v a="$hex" '$4 == "0A" && $2 == a { print $10 }' "$4/net/tcp" 2> /dev/null); do
    holds_socket "$4" "$pid" "$inode" || return 1
    found=1
  done
  [ "$found" -eq 1 ]
}

# answers_http: something accepts an HTTP request on BASE (any status).
answers_http() { curl -s -o /dev/null --max-time 2 "$BASE/"; }

# answer_200: one transfer of GET /openapi.json that succeeds (curl exits 0) with the status 200; a redirect, an error
# status and a transfer that broke off after the status line was read are not.
answer_200() {
  local code
  code="$(curl -s -o /dev/null --max-time 2 -w '%{http_code}' "$BASE/openapi.json")" || return 1
  [ "$code" = 200 ]
}

# wait_ready <pid> <seconds> <proc folder>: within <seconds> the demo answers GET /openapi.json (answer_200) AND the
# process <pid>, which this script started, is the only one that listens on the exact address of BASE both before and
# after that answer, so that the answer cannot have come from another process that held the address in between. Fails
# at once when the process exits.
wait_ready() {
  local pid="$1" limit="$2" host port
  host="$(host_of "$BASE")"
  port="$(port_of "$BASE")"
  SECONDS=0
  while [ "$SECONDS" -lt "$limit" ]; do
    if ! kill -0 "$pid" 2> /dev/null; then
      echo "run-suite: the demo process $pid exited before it answered"
      return 1
    fi
    if owns_address "$pid" "$host" "$port" "$3" && answer_200 && owns_address "$pid" "$host" "$port" "$3"; then
      return 0
    fi
    sleep 0.5
  done
  echo "run-suite: the demo process $pid did not answer 200 on $BASE as the owner of $host:$port within $limit s"
  return 1
}
