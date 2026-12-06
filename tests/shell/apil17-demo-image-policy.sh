#!/usr/bin/env bash
# Provenance: APIL-17. The policy of the production demo image (§601.4, docs/demo-image.md), read from the files:
# docker/demo/Dockerfile, the root .dockerignore, docker-compose.yml and .env. usage: apil17-demo-image-policy.sh [repo]
set -uo pipefail

repo="${1:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)}"
dockerfile="$repo/docker/demo/Dockerfile"
testfile="$repo/docker/test/Dockerfile"
ignore="$repo/.dockerignore"
compose="$repo/docker-compose.yml"
env_file="$repo/.env"
failures=0

fail() {
  printf 'FAIL: %s\n' "$*" >&2
  failures=$((failures + 1))
}

for file in "$dockerfile" "$testfile" "$ignore" "$compose" "$env_file"; do
  [ -f "$file" ] || { fail "missing file: ${file#"$repo"/}"; }
done
[ "$failures" -eq 0 ] || exit 1

# The instructions of the Dockerfile with comments and blank lines removed; continuation lines are joined.
instructions() {
  sed -e 's/^[[:space:]]*#.*$//' "$1" | sed -e ':a' -e '/\\$/N; s/\\\n[[:space:]]*/ /; ta' | grep -v '^[[:space:]]*$'
}
all="$(instructions "$dockerfile")"
froms="$(grep -E '^FROM ' <<<"$all")"
final="$(awk '/^FROM /{n=0} {a[n++]=$0} END{for(i=0;i<n;i++)print a[i]}' <<<"$all")"

[ "$(grep -c . <<<"$froms")" -ge 2 ] || fail "the Dockerfile is not multi-stage (two FROM lines at least)"

# The project never pins an exact version: an image is named by its major version only (10.0, 10.0-noble-chiseled),
# with no patch number and no digest.
test_froms="$(instructions "$testfile" | grep -E '^FROM ')"
while read -r _ image _; do
  if ! [[ "$image" =~ ^[a-z0-9./_-]+:[0-9]+(\.[0-9]+)?(-[a-z]+)*$ ]]; then
    fail "FROM $image: not a major-version tag (no patch number, no digest, no latest)"
  fi
done <<<"$froms
$test_froms"

final_from="$(head -n1 <<<"$final")"
[[ "$final_from" == FROM\ mcr.microsoft.com/dotnet/aspnet:*-noble-chiseled\ * ]] \
  || fail "the final stage is not the chiseled ASP.NET image: $final_from"

sdk_tag() { grep -E '^FROM mcr.microsoft.com/dotnet/sdk:' <<<"$1" | head -n1 | grep -oE 'sdk:[^ ]+'; }
[ -n "$(sdk_tag "$all")" ] || fail "the build stage does not name the SDK image"
[ "$(sdk_tag "$all")" = "$(sdk_tag "$(instructions "$testfile")")" ] \
  || fail "the SDK of the demo image differs from docker/test/Dockerfile: $(sdk_tag "$all")"

user_line="$(grep -E '^USER ' <<<"$final" | tail -n1)"
case "$user_line" in
  'USER $APP_UID' | 'USER ${APP_UID}') ;;
  USER\ [1-9][0-9]*) ;;
  *) fail "the final stage does not run as a non-root user (USER line: '${user_line:-none}')" ;;
esac

health="$(grep -E '^HEALTHCHECK ' <<<"$final")"
[[ "$health" == *'CMD ["'* ]] || fail "the final stage has no HEALTHCHECK in exec form (no shell in the chiseled image)"
[[ "$health" == *'"--health"]' ]] || fail "the HEALTHCHECK does not end with the exact argument \"--health\""
grep -qE '\b(curl|wget)\b' <<<"$final" && fail "the final stage uses curl or wget, which chiseled does not have"
grep -qE '^ENTRYPOINT \["' <<<"$final" || fail "the final stage has no exec-form ENTRYPOINT"
grep -qE ':latest|^FROM [^:@ ]+( |$)' <<<"$froms" && fail "a FROM line names latest or no tag"

for entry in '*' '**/bin/' '**/obj/'; do
  grep -qxF -- "$entry" "$ignore" || fail ".dockerignore lacks the line '$entry'"
done
for leak in '!.git' '!.env' '!.dev-data' '!.dev-temp' '!tests' '!artifacts'; do
  grep -qE "^${leak}(/|\$)" "$ignore" && fail ".dockerignore lets '$leak' into the build context"
done

grep -qE '^\s+dockerfile: docker/demo/Dockerfile$' "$compose" || fail "compose does not build docker/demo/Dockerfile"
grep -qF -- '"${APILITE_DEMO_BIND:-127.0.0.1}:${APILITE_DEMO_PORT:-5088}:8080"' "$compose" \
  || fail "compose does not publish 8080 on \${APILITE_DEMO_BIND:-127.0.0.1}:\${APILITE_DEMO_PORT:-5088}"
grep -qE '^\s+read_only: true$' "$compose" || fail "compose does not set read_only: true"
grep -qE '^\s+- ALL$' "$compose" || fail "compose does not drop every capability"
grep -qF -- 'no-new-privileges:true' "$compose" || fail "compose lacks no-new-privileges"
grep -qE '^\s+privileged:|network_mode: *host' "$compose" && fail "compose asks for privileges or the host network"

port="$(sed -n 's/^APILITE_DEMO_PORT=\(.*\)$/\1/p' "$env_file")"
[[ "$port" =~ ^[0-9]+$ ]] && [ "$port" -ge 1024 ] && [ "$port" -le 65535 ] \
  || fail ".env: APILITE_DEMO_PORT is not a port from 1024 to 65535: '$port'"
bind="$(sed -n 's/^APILITE_DEMO_BIND=\(.*\)$/\1/p' "$env_file")"
[ "$bind" = "127.0.0.1" ] || fail ".env: APILITE_DEMO_BIND is not the loopback 127.0.0.1"
grep -qiE '^[A-Z_]*(PASSWORD|SECRET|TOKEN|KEY)[A-Z_]*=' "$env_file" && fail ".env holds a secret-looking variable"

[ "$failures" -eq 0 ] || exit 1
echo "PASS apil17-demo-image-policy: major-only images, chiseled, non-root, exec HEALTHCHECK, ignore, compose"
