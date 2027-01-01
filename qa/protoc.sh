#!/usr/bin/env bash
set -u
work="$(mktemp -d)"
cd "$work"

proto() { printf 'syntax = "proto3";\npackage p;\n%s\n' "$2" > "$1.proto"; }

proto case_userid 'message M { optional string userid = 1; optional string userId = 2; }'
proto case_orderid 'message M { optional string orderid = 1; optional string orderId = 2; }'
proto case_Id 'message M { optional string Id = 1; optional string id = 2; }'
proto under_id 'message M { optional string _id = 1; optional string id = 2; }'
proto snake_camel 'message M { optional string order_id = 1; optional string orderId = 2; }'
proto enum_case 'enum Rate { Rate_Mbps = 0; Rate_MBps = 1; }'
proto enum_unspecified 'enum S { S_UNSPECIFIED = 0; S_Unspecified = 1; }'
proto names_ok 'message Line { optional string Line = 1; } service Orders { rpc Get(Line) returns (Line); }'
proto service_message 'message Orders {} service Orders { rpc Get(Orders) returns (Orders); }'

run() {
  echo "##### $1"
  "$@" --version
  for f in *.proto; do
    if out="$("$@" -I . --descriptor_set_out=/dev/null "$f" 2>&1)"; then
      echo "ACCEPTED $f ${out}"
    else
      echo "REFUSED  $f ${out}"
    fi
  done
}

run protoc
python3 -m venv "$work/venv"
"$work/venv/bin/pip" install --quiet grpcio-tools
run "$work/venv/bin/python" -m grpc_tools.protoc
