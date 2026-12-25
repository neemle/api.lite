#!/usr/bin/env bash
# APIL-134 AC 3(ii): the demo image of docker/demo/Dockerfile, unedited, built with the consumer's validation rules
# (tests/PackConsumer/ValidationBodies.cs) beside the demo's own code, then run and called with bodies that break one
# rule kind each. The build context is a copy in a temporary folder, so nothing of the repository is changed. Fails at
# an IL2xxx or IL3xxx line of the build, at a wrong answer and at a stopped server. CI runs it (job 6 curl-prod).
# usage: tests/AotValidationProbe/run.sh
set -euo pipefail
unset CDPATH

probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$probe/../.." && pwd)"
work="$(mktemp -d)"
readonly probe repo work
readonly name="apilite-aot-validation-$$" client="mcr.microsoft.com/dotnet/sdk:10.0"
# The image has no tag: each run keeps the ID of its own build, so two runs on one host cannot swap images.
readonly image_id="$work/image-id"
cleanup() {
  docker rm -f "$name" > /dev/null 2>&1 || true
  [ ! -s "$image_id" ] || docker image rm --force "$(cat "$image_id")" > /dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

readonly context="$work/context" log="$work/publish.log"
mkdir "$context"
sources="$(cd "$repo" && find src demo \( -name bin -o -name obj \) -prune -o -print)"
tar -C "$repo" --no-recursion -cf - -T - <<<"$sources" | tar -C "$context" -xf -
cp "$repo/Directory.Build.props" "$repo/global.json" "$repo/nuget.config" "$repo/README.md" "$repo/LICENSE" \
  "$repo/.dockerignore" "$context/"
# An assembly has one [McpToolHost] and the demo declares it, so the consumer's host is left out and its tool joins the
# demo's host.
sed -e '/^\[McpToolHost\]$/d' -e '/^public partial class ValidatedHost : McpHost;$/d' \
  "$repo/tests/PackConsumer/ValidationBodies.cs" > "$context/demo/ValidationBodies.cs"

build=(docker build --progress=plain --no-cache-filter build -f "$repo/docker/demo/Dockerfile" --iidfile "$image_id"
  "$context")
echo "+ ${build[*]}"
status=0
"${build[@]}" > "$log" 2>&1 || status=$?
cat "$log"
warnings="$(grep -cE 'IL[23][0-9]{3}' "$log" || true)"
echo "run.sh: docker build exit $status, IL2xxx/IL3xxx lines: $warnings"
[ "$status" -eq 0 ] && [ "$warnings" -eq 0 ] || exit 1
grep -qF 'ApiLiteDemo -> /out/' "$log" || { echo "run.sh: the log shows no publish of the demo" >&2; exit 1; }

docker run --detach --name "$name" --pull never --no-healthcheck "$(cat "$image_id")" > /dev/null
result=0
docker run --rm -i --network "container:$name" "$client" bash -s < "$probe/requests.sh" || result=$?
docker logs "$name" 2>&1 | tail -n 40
running="$(docker inspect --format '{{.State.Running}}' "$name")"
[ "$running" = true ] || { echo "run.sh: the server stopped" >&2; exit 1; }
echo "run.sh: exit $result"
exit "$result"
