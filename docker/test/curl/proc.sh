#!/usr/bin/env bash
# The demo process of the stage-3 curl suite (docs/testing.md, "The curl suite"): start it, know that it is the process
# that answers, stop it. Sourced by run-suite.sh and harness-selftest.sh (which gives these functions a fake curl and a
# fake /proc); it runs nothing by itself. Needs lib.sh (BASE).

# port_of <base url>: the port in the url.
port_of() {
  local hostport="${1#*://}"
  echo "${hostport##*:}"
}

# owns_port <pid> <port> <proc folder>: the process <pid> holds a listening TCP socket on <port>. It reads
# <proc>/net/tcp and tcp6 for the inodes of the listening sockets of that port and <proc>/<pid>/fd for the sockets the
# process holds, so another process that listens on the port does not count.
owns_port() {
  local pid="$1" hex inode fds
  hex="$(printf '%04X' "$2")"
  fds="$(ls -l "$3/$pid/fd" 2> /dev/null || true)"
  for inode in $(awk -v h=":$hex" '$4 == "0A" && substr($2, length($2) - 4) == h { print $10 }' \
    "$3/net/tcp" "$3/net/tcp6" 2> /dev/null); do
    [[ "$fds" == *"socket:[$inode]"* ]] && return 0
  done
  return 1
}

# answers_http: something accepts an HTTP request on BASE (any status).
answers_http() { curl -s -o /dev/null --max-time 2 "$BASE/"; }

# wait_ready <pid> <seconds> <proc folder>: within <seconds> the demo answers /openapi.json with a success status AND
# the process <pid>, which this script started, is the one that owns the port. Fails at once when the process exits.
wait_ready() {
  local pid="$1" limit="$2" port
  port="$(port_of "$BASE")"
  SECONDS=0
  while [ "$SECONDS" -lt "$limit" ]; do
    if ! kill -0 "$pid" 2> /dev/null; then
      echo "run-suite: the demo process $pid exited before it answered"
      return 1
    fi
    if curl -sf -o /dev/null --max-time 2 "$BASE/openapi.json" && owns_port "$pid" "$port" "$3"; then return 0; fi
    sleep 0.5
  done
  echo "run-suite: the demo process $pid did not answer on $BASE as the owner of port $port within $limit s"
  return 1
}
