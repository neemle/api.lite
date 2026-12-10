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
