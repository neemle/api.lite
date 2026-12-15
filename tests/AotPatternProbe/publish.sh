#!/usr/bin/env bash
# APIL-151: the NativeAOT publish of this probe through docker/demo/Dockerfile, unedited, on a build context that holds
# what .dockerignore lets in, with the probe standing where the demo stands. Fails at any IL2xxx or IL3xxx line.
# usage: tests/AotPatternProbe/publish.sh <empty work folder> <image tag>
set -euo pipefail

[ "$#" -eq 2 ] || { echo "usage: publish.sh <empty work folder> <image tag>" >&2; exit 2; }
readonly tag="$2"
removal="$(docker image rm --force "$tag" 2>&1)" || [[ $removal == *"No such image"* ]] ||
  { echo "publish.sh: cannot remove the image tag $tag: $removal" >&2; exit 1; }
probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$probe/../.." && pwd)"
work="$(cd "$1" && pwd)"
readonly probe repo work
[ -z "$(ls -A "$work")" ] || { echo "publish.sh: $work is not empty" >&2; exit 2; }

readonly context="$work/context" log="$work/publish.log" image_id="$work/image-id"
mkdir -p "$context/demo"
tar -C "$repo" --exclude=bin --exclude=obj --exclude=.dev-data --exclude=.dev-temp -cf - src | tar -C "$context" -xf -
cp "$repo/Directory.Build.props" "$repo/global.json" "$repo/nuget.config" "$repo/README.md" "$repo/LICENSE" \
  "$repo/.dockerignore" "$context/"
cp "$repo/demo/Directory.Build.props" "$repo/demo/Directory.Build.targets" "$probe"/*.cs "$context/demo/"
cp "$probe/AotPatternProbe.csproj.template" "$context/demo/ApiLiteDemo.csproj"

build=(docker build --progress=plain --no-cache-filter build -f "$repo/docker/demo/Dockerfile" --iidfile "$image_id"
  "$context")
echo "+ ${build[*]}" | tee "$log"
status=0
"${build[@]}" >> "$log" 2>&1 || status=$?
tail -n 25 "$log"
warnings="$(grep -cE 'IL[23][0-9]{3}' "$log" || true)"
echo "publish.sh: docker build exit $status, IL2xxx/IL3xxx lines: $warnings, log: $log"
[ "$status" -eq 0 ] && [ "$warnings" -eq 0 ] || exit 1
grep -qF 'ApiLiteDemo -> /out/' "$log" || { echo "publish.sh: the log shows no publish of the probe" >&2; exit 1; }
docker tag "$(cat "$image_id")" "$tag"
echo "publish.sh: image $tag"
