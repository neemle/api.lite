#!/usr/bin/env bash
# APIL-151: the NativeAOT publish of this probe through docker/demo/Dockerfile, unedited, on a build context that holds
# what .dockerignore lets in, with the probe standing where the demo stands. Fails at any IL2xxx or IL3xxx line.
# usage: tests/AotPatternProbe/publish.sh <empty work folder> <image tag>
set -euo pipefail
unset CDPATH

if [ "$#" -ne 2 ] || [[ ! $2 =~ ^apilite-[a-z0-9._-]+:[A-Za-z0-9_][A-Za-z0-9._-]*$ ]]; then
  echo "usage: publish.sh <empty work folder outside src> <image tag apilite-<name>:<tag>>" >&2
  echo "The image tag is removed first and set again only after every check passed." >&2
  exit 2
fi
readonly tag="$2"
removal="$(docker image rm --force "$tag" 2>&1)" || [[ $removal == *"No such image"* ]] ||
  { echo "publish.sh: cannot remove the image tag $tag: $removal" >&2; exit 1; }
if [ -z "$1" ] || [ "$1" = - ] || [ ! -d "$1" ]; then
  echo "publish.sh: not a folder: '$1'" >&2
  exit 2
fi
probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$probe/../.." && pwd)"
work="$(cd -- "$1" && pwd -P)"
readonly probe repo work
folder="$work"
while :; do
  [ ! "$folder" -ef "$repo/src" ] || { echo "publish.sh: the work folder must not be inside src" >&2; exit 2; }
  [ "$folder" != "$(dirname "$folder")" ] || break
  folder="$(dirname "$folder")"
done
listing="$(ls -A -- "$work")"
[ -z "$listing" ] || { echo "publish.sh: $work is not empty" >&2; exit 2; }

sources="$(cd "$repo" && find src \( -name bin -o -name obj -o -name .dev-data -o -name .dev-temp \) -prune -o -print)"
readonly context="$work/context" log="$work/publish.log" image_id="$work/image-id"
mkdir "$context"
mkdir "$context/demo"
tar -C "$repo" --no-recursion -cf - -T - <<<"$sources" | tar -C "$context" -xf -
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
echo "publish.sh: every check passed, setting the image tag $tag"
docker tag "$(cat "$image_id")" "$tag"
