# APIL-243, throwaway: the stock-client self-test must be green on the stage and red on each broken copy of it.
set -u
image=apil243-test
docker build -q -t "$image" docker/test > /dev/null || exit 1
status=0
run_copy() { # <label> <want: green|red> <file> [sed expression]
  local label="$1" want="$2" file="$3" expression="${4:-}" copy got=green
  copy="$(mktemp -d)"
  cp -R docker tests "$copy/"
  if [ -n "$expression" ]; then
    sed -i "$expression" "$copy/$file"
    if cmp -s "$file" "$copy/$file"; then echo "MUTANT $label: the expression changed nothing"; status=1; return; fi
  fi
  chmod -R a+rX "$copy"
  docker run --rm --network none --user 1000:1000 --workdir /src --mount "type=bind,src=$copy,dst=/src,readonly" \
    "$image" bash /src/tests/shell/stock-clients.sh > "$copy.log" 2>&1 || got=red
  echo "MUTANT $label: $got (want $want)"
  grep -E '^(FAIL|PASS stock)' "$copy.log" | head -6
  [ "$got" = "$want" ] || status=1
}
stage=docker/test/prod-target.sh
run_copy none green "$stage"
run_copy no-leftover-clients red "$stage" '/# What a run that was killed left behind./{n;d;}'
run_copy no-leftover-network red "$stage" '/^  docker network rm "\$network"/d'
run_copy no-ipv6-isolation red "$stage" 's/ *-o com.docker.network.bridge.gateway_mode_ipv6=isolated)/)/'
run_copy no-address-check red "$stage" 's/"Gateway":"/"NoSuchKey":"/'
run_copy no-crlf red "$stage" '/^{ sub(\/\\r\$\/, "") }$/d'
exit "$status"
