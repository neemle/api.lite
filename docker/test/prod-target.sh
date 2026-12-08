# The targets of stages 6 and 7 (docs/testing.md): the production image of the demo and the root docker-compose.yml
# stack, started on the host's Docker for the curl suite. Sourced by docker/test/run.sh (only when one of those stages
# runs); it runs nothing by itself and needs run.sh's $repo and $image.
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

# probe_health <container>: the image's own health probe (its HEALTHCHECK command, ./ApiLiteDemo --health, run in the
# container) succeeds within 30 s. The probe is run here at once: the daemon's first scheduled check comes later.
probe_health() {
  local tries=0
  while [ "$tries" -lt 30 ]; do
    if docker exec "$1" ./ApiLiteDemo --health > /dev/null 2>&1; then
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

# image_facts: the image the demo's container runs (by id, not by tag, which another run may move) and the runtime the
# floating-major image resolved to: the log must say which one it ran on.
image_facts() {
  local id
  id="$(docker inspect --format '{{.Image}}' "$target_container")"
  echo "image $id"
  docker image inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$id" |
    grep -E '^(DOTNET_VERSION|ASPNET_VERSION)='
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
