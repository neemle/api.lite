# The targets of stages 6 and 7 (docs/testing.md): the production image of the demo and the root docker-compose.yml
# stack, started on the host's Docker for the curl suite, and the stock clients stage 6 runs against that image. Sourced
# by docker/test/run.sh (only when stage 6, 7 or dast runs); it runs nothing by itself and needs run.sh's $repo, $image
# and log_to.
#
# The test container of the stage shares the network of the demo's container (docker run --network container:<id>), so
# the suite calls the demo on its own loopback, 127.0.0.1:8080, and nothing is published for the suite. Every container
# here is named after this repository's test image tag, so two worktrees never stop each other's containers, and the
# stack's host port is the one Docker picks, so two stacks never fight for 5088.

demo_port_in_container=8080
stack_facts_format='readonly={{.HostConfig.ReadonlyRootfs}} cap_drop={{.HostConfig.CapDrop}} '\
'security_opt={{.HostConfig.SecurityOpt}}'

# The part of the test image's tag that tells this worktree from another: the digest and the folder name (or "local" in
# CI). The names of this run's containers, images and stack all end with its first 12 characters.
target_ident() {
  local suffix="${image#*:}"
  printf '%s' "${suffix:0:12}"
}

# What stops the target again is the name of a function in $target_cleanup (run.sh calls it when the run ends, whatever
# the status).

remove_prod_container() {
  docker rm -f "$(target_container_name)" > /dev/null
}

stack_name() { printf 'apilite-prod-%s' "$(target_ident)"; }
target_container_name() { printf 'apilite-curl-prod-%s' "$(target_ident)"; }

# stack_compose <args...>: docker compose on the root docker-compose.yml, as the stack of this run. The host port is
# left to Docker (0) and the bind address to the file's default, whatever the caller's environment says.
stack_compose() {
  env -u APILITE_DEMO_BIND APILITE_DEMO_PORT=0 docker compose -p "$(stack_name)" -f "$repo/docker-compose.yml" "$@"
}

stop_prod_stack() {
  stack_compose down --timeout 5 > /dev/null
}

# The health test the image must declare, and the one probe_health runs: an exec-form command naming the binary (the
# image has no shell and no curl, so nothing else could run in it).
expected_health_test='CMD ./ApiLiteDemo --health'

# image_health_test <container>: the health test the image declares, as one line of words (CMD first, then the exec-form
# arguments), empty when the image declares none.
image_health_test() {
  docker inspect --format '{{if .Config.Healthcheck}}{{range .Config.Healthcheck.Test}}{{println .}}{{end}}{{end}}' "$1" |
    tr '\n' ' ' | sed -e 's/ *$//'
}

# probe_health <container>: the image's own health probe, the HEALTHCHECK command the image declares, run in the
# container, succeeds within 30 s. The declared command is the one that is run, and it must be the exec-form
# ./ApiLiteDemo --health: an image with no health test, a shell-form one or another binary fails at once (a probe that
# the Dockerfile does not declare would pass unnoticed). The probe is run here at once: the daemon's first scheduled
# check comes later.
probe_health() {
  local declared tries=0
  declared="$(image_health_test "$1")"
  if [ "$declared" != "$expected_health_test" ]; then
    echo "run.sh: the image declares the health test '${declared:-none}', not '$expected_health_test'" >&2
    return 1
  fi
  while [ "$tries" -lt 30 ]; do
    # shellcheck disable=SC2086  # the declared test is words without spaces inside: CMD is dropped, the rest is run
    if docker exec "$1" ${declared#CMD } > /dev/null 2>&1; then
      return 0
    fi
    tries=$((tries + 1))
    sleep 1
  done
  echo "run.sh: the demo in $1 did not pass its own health probe within 30 s" >&2
  docker logs "$1" >&2 || true
  return 1
}

# start_prod_image: stage 6. Builds docker/demo/Dockerfile as this worktree's own image tag and runs it as it ships
# (no override of its user, its port or its entrypoint). Leaves the container's name in $target_container.
start_prod_image() {
  local demo_image="apilite-demo-test:$(target_ident)"
  echo "--- curl-prod: docker build -f docker/demo/Dockerfile -t $demo_image ."
  docker build --quiet -f "$repo/docker/demo/Dockerfile" -t "$demo_image" "$repo" > /dev/null
  target_container="$(target_container_name)"
  docker rm -f "$target_container" > /dev/null 2>&1 || true
  target_cleanup=remove_prod_container
  docker run --detach --name "$target_container" "$demo_image" > /dev/null
}

# start_prod_stack: stage 7. The root docker-compose.yml as it is: `docker compose up --build`, in a project of its own.
# Leaves the demo container's id in $target_container.
start_prod_stack() {
  echo "--- prod: docker compose -p $(stack_name) -f docker-compose.yml up --build --detach"
  target_cleanup=stop_prod_stack
  stack_compose down --timeout 5 > /dev/null 2>&1 || true
  stack_compose up --build --detach --quiet-pull > /dev/null
  target_container="$(stack_compose ps --quiet demo)"
  [ -n "$target_container" ] || { echo "run.sh: the stack has no demo container" >&2; return 1; }
}

# image_facts: what the demo's container runs, for the stage's image-info log: the image by id (the id is the hash of
# its config and layers, so it names the exact binary; a tag is not used because another run may move it), its
# platform, user, entrypoint, declared health test and size, and the files of the container (image_contents, which
# fails the stage on any file but the binary). The image has no separate runtime, so there is no runtime version to
# read; the SDK that built it is not recorded in the image (that would be a file or a label added only for the log).
image_facts() {
  local id c="$target_container"
  id="$(docker inspect --format '{{.Image}}' "$c")" || return 1
  echo "image $id"
  echo "platform $(docker image inspect --format '{{.Os}}/{{.Architecture}}' "$id")"
  echo "user $(docker image inspect --format '{{.Config.User}}' "$id")"
  echo "entrypoint $(docker image inspect --format '{{json .Config.Entrypoint}}' "$id")"
  echo "healthcheck $(docker image inspect --format '{{json .Config.Healthcheck.Test}}' "$id")"
  echo "size $(docker image inspect --format '{{.Size}}' "$id")"
  image_contents
}

# image_contents: the files of the container (docker export), listed, and required to be the one binary /app/ApiLiteDemo
# and the entries docker itself creates in every container (the mount points and files of /dev, /proc, /sys, /etc and
# the init binary compose adds). Anything else, such as a shell, the debug symbols or a passwd file, fails.
image_contents() {
  local listing stray
  listing="$(docker export "$target_container" | tar -t)" || return 1
  echo "files:"
  echo "$listing"
  stray="$(grep -vxE '\.dockerenv|app/|app/ApiLiteDemo|dev/|dev/.*|etc/|etc/(hostname|hosts|mtab|resolv\.conf)|proc/|sbin/|sbin/docker-init|sys/' <<<"$listing")" || true
  if [ -n "$stray" ] || ! grep -qxF 'app/ApiLiteDemo' <<<"$listing"; then
    echo "image_contents: the container holds more than the binary (or lacks it); not expected: ${stray:-app/ApiLiteDemo}"
    return 1
  fi
}

# stack_facts: what the root compose file adds to the image, read from the running container and checked: a read-only
# file system, every capability dropped, no-new-privileges, and the port published on the loopback only.
stack_facts() {
  local c="$target_container" facts port want="readonly=true cap_drop=[ALL] security_opt=[no-new-privileges:true]"
  facts="$(docker inspect --format "$stack_facts_format" "$c")"
  port="$(docker port "$c" "$demo_port_in_container/tcp" | head -n 1)"
  echo "$facts"
  echo "published=$port"
  [ "$facts" = "$want" ] || { echo "stack_facts: the container is not '$want'"; return 1; }
  case "$port" in
    127.0.0.1:*) ;;
    *) echo "stack_facts: the demo is not published on the loopback only"; return 1 ;;
  esac
}

# The stock clients of stage 6 (docs/testing.md "Stock clients", docker/test/clients/README): each folder
# docker/test/clients/<name>/ is one client image (Dockerfile) and the list of cases it must answer for (pass.txt).

client_alias=demo
client_deadline_seconds=120
# The Docker client adds the proxy of its own configuration (~/.docker/config.json, "proxies"), credentials included, to
# every container it creates. A client has no way out to use one and no need of it; an empty value given here wins.
client_no_proxy=(--env HTTP_PROXY= --env http_proxy= --env HTTPS_PROXY= --env https_proxy= --env FTP_PROXY=
  --env ftp_proxy= --env NO_PROXY= --env no_proxy= --env ALL_PROXY= --env all_proxy=)
# The clients' network: internal (no route out), and no address of the Docker host on it, IPv4 or IPv6.
client_network_options=(--internal -o com.docker.network.bridge.gateway_mode_ipv4=isolated
  -o com.docker.network.bridge.gateway_mode_ipv6=isolated)

client_container_name() { printf 'apilite-client-%s-%s' "$(target_ident)" "$1"; }
client_image_name() { printf 'apilite-client-%s:%s' "$1" "$(target_ident)"; }
client_network_name() { printf 'apilite-clients-%s' "$(target_ident)"; }

# Reads the pass list, then the client's output on standard input, and prints one line for each thing that is wrong.
# With -v client=<name>, -v status=<the client's exit status, timeout or unread> and -v broken=1 when docker failed on
# its output or its removal; exits 1 when something was wrong. A broken run is never said to have passed.
client_judge='
function bad(text) { print "stock-client " client ": " text; failed = 1 }
# what follows the first count words of the line, without the spaces and tabs around it
function after(count,    rest) {
  rest = $0
  sub(/^[ \t]+/, "", rest)
  while (count-- > 0) sub(/^[^ \t]+[ \t]*/, "", rest)
  sub(/[ \t]+$/, "", rest)
  return rest
}
function list(id, why) {
  if (id in listed) bad("pass.txt: lists \047" id "\047 twice")
  listed[id] = 1
  total++
  if (why != "") { expected[id] = why; expected_total++ }
}
function result_fail(id, why) {
  failures++
  if (!(id in expected)) bad("case \047" id "\047 failed: " why)
  else if (why != expected[id])
    bad("case \047" id "\047 failed for \047" why "\047, not for the listed reason \047" expected[id] "\047")
}
function check_status() {
  if (status == "timeout") bad("the client did not end within its deadline")
  else if (status == "unread") bad("docker could not say whether the client ended")
  else if (status != "0" && status != "1") bad("the client ended with status " status)
  else if (status == "1" && !failures) bad("the client exited 1 with no failed case")
  else if (status == "0" && failures) bad("the client exited 0 with a failed case")
}
# CRLF line ends are read as LF, in the pass list and in the output.
{ sub(/\r$/, "") }
FILENAME == ARGV[1] {
  if (NF == 0 || $1 ~ /^#/) next
  if ($1 == "expect-fail") {
    if (NF < 3) bad("pass.txt: expect-fail needs a case and its reason: " $0)
    else list($2, after(2))
  } else if (NF > 1) bad("pass.txt: not one case name: " $0)
  else list($1, "")
  next
}
/^(PASS|FAIL) / {
  if ($2 in seen) bad("case \047" $2 "\047 printed more than one result")
}
/^PASS / {
  if (NF != 2) bad("not a result line: " $0)
  else {
    seen[$2] = 1
    if ($2 in expected) bad("case \047" $2 "\047 passed; the list expects it to fail: " expected[$2])
  }
}
/^FAIL / {
  seen[$2] = 1
  result_fail($2, after(2))
}
END {
  if (!total) bad("pass.txt lists no case")
  for (id in listed) if (!(id in seen)) bad("listed case \047" id "\047 did not run")
  check_status()
  if (!failed && broken != "1")
    print "stock-client " client ": passed (" total " listed case(s), " expected_total + 0 " of them expected to fail)"
  exit failed
}
'

# find_stock_clients: leaves the names of the client folders in $stock_clients, separated by spaces; fails, naming every
# fault, when a folder's name is not fit for a container name or a folder lacks one of its two files.
find_stock_clients() {
  local folder name file faults=0
  stock_clients=""
  for folder in "$repo"/docker/test/clients/*/; do
    [ -d "$folder" ] || continue
    name="${folder%/}"
    name="${name##*/}"
    case "$name" in
      -* | *[!a-z0-9-]*)
        echo "run.sh: stock client folder '$name' is not lower-case letters, digits and dashes" >&2
        faults=1
        ;;
    esac
    for file in Dockerfile pass.txt; do
      [ -f "$folder$file" ] || { echo "run.sh: stock client folder '$name' has no $file" >&2; faults=1; }
    done
    stock_clients="$stock_clients $name"
  done
  return "$faults"
}

remove_stock_clients() {
  local name
  for name in $stock_clients; do
    docker rm -f "$(client_container_name "$name")" > /dev/null 2>&1 || true
  done
}

# The cleanup of stage 6 when it has clients: they go first, then the demo, then the network they shared.
remove_prod_and_clients() {
  remove_stock_clients
  remove_prod_container
  docker network rm "$(client_network_name)" > /dev/null 2>&1 || true
}

# create_client_network <name>: makes the clients' network and checks that the Docker host has no address on it. Gateway
# mode "isolated" needs Docker Engine 28.0: 25 and 26 take the option, ignore it and leave the host reachable (27
# refuses it), so what was made is checked, not the option.
create_client_network() {
  local addresses
  docker network create "${client_network_options[@]}" "$1" > /dev/null || return 1
  addresses="$(docker network inspect --format '{{json .IPAM.Config}}' "$1")" || return 1
  case "$addresses" in
    *'"Gateway":"'[0-9a-fA-F:]*)
      echo "run.sh: the Docker host has an address on the stock clients' network ($addresses): Docker Engine 28.0" \
        "or newer is needed, so no client runs" >&2
      return 1
      ;;
    '['*) ;;
    *)
      echo "run.sh: cannot read the addresses of the stock clients' network: '$addresses'" >&2
      return 1
      ;;
  esac
}

build_stock_client() {
  docker build --progress=plain -t "$(client_image_name "$1")" "$repo/docker/test/clients/$1" 2>&1 |
    log_to curl-prod "build-client-$1"
}

# start_stock_client <name>: the client's container, on the clients' network and nothing else: no mount, no published
# port, no capability, the name the demo answers to and empty proxy variables.
start_stock_client() {
  docker run --detach --name "$(client_container_name "$1")" --network "$(client_network_name)" --cap-drop ALL \
    --security-opt no-new-privileges "${client_no_proxy[@]}" --env "SERVER_HOST=$client_alias" \
    "$(client_image_name "$1")" > /dev/null
}

# client_status <container>: its exit status once it ended, or "timeout" once the deadline passed. The clock decides,
# so the time docker takes to answer counts, and an end read after the deadline is not taken as in time. Fails when
# docker does not say whether it runs.
client_status() {
  local started=$SECONDS running
  while :; do
    running="$(docker inspect --format '{{.State.Running}}' "$1")" || return 1
    if [ $((SECONDS - started)) -ge "$client_deadline_seconds" ]; then
      echo timeout
      return 0
    fi
    case "$running" in
      false) break ;;
      true) sleep 1 ;;
      *) return 1 ;;
    esac
  done
  docker inspect --format '{{.State.ExitCode}}' "$1"
}

# client_output <container> <name>: what the client printed. It is then removed. Fails, saying why, when docker cannot
# give the whole output or cannot remove the container.
client_output() {
  local result=0
  docker logs "$1" 2>&1 || { echo "stock-client $2: docker could not give its whole output"; result=1; }
  docker rm -f "$1" > /dev/null 2>&1 || { echo "stock-client $2: its container could not be removed"; result=1; }
  return "$result"
}

# run_stock_client <name>: builds and runs the client, removes it, and logs its output with the verdict on it. It is
# called where errexit is off, so each step that can fail says so itself.
run_stock_client() {
  local name="$1" container status output verdict result=0
  container="$(client_container_name "$name")"
  echo "--- curl-prod: stock client $name (docker/test/clients/$name)"
  build_stock_client "$name" || { echo "stock-client $name: its image did not build" >&2; return 1; }
  start_stock_client "$name" || { echo "stock-client $name: its container did not start" >&2; return 1; }
  status="$(client_status "$container")" || status=unread
  output="$(client_output "$container" "$name")" || result=1
  verdict="$(printf '%s\n' "$output" | awk -v client="$name" -v status="$status" -v broken="$result" \
    "$client_judge" "$repo/docker/test/clients/$name/pass.txt" -)" || result=1
  printf '%s\n%s\n' "$output" "$verdict" | log_to curl-prod "client-$name" || return 1
  return "$result"
}

# run_stock_clients: every client folder, one after the other, against the demo of stage 6 on an internal network of
# this run, where the demo answers as "demo" on its own port. All of them run, and then the step fails if one did. With
# no client folder it calls nothing.
run_stock_clients() {
  local name network failed=0
  find_stock_clients || return 1
  [ -n "$stock_clients" ] || return 0
  network="$(client_network_name)"
  target_cleanup=remove_prod_and_clients
  # What a run that was killed left behind.
  remove_stock_clients
  docker network rm "$network" > /dev/null 2>&1 || true
  create_client_network "$network"
  docker network connect --alias "$client_alias" "$network" "$target_container"
  for name in $stock_clients; do
    run_stock_client "$name" || failed=1
  done
  [ "$failed" -eq 0 ] || { echo "run.sh: a stock client failed (the stock-client lines above say why)" >&2; return 1; }
}
