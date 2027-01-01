#!/usr/bin/env bash
set -euo pipefail
unset CDPATH

probe="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$probe/../.." && pwd)"
work="$(mktemp -d)"
readonly probe repo work
readonly image_id="$work/image-id" tag="apilite-aot-protocol:run-$$-$RANDOM$RANDOM"
cleanup() {
  docker image rm "$tag" > /dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

readonly context="$work/context" log="$work/publish.log"
mkdir "$context"
sources="$(cd "$repo" && find src \( -name bin -o -name obj \) -prune -o -print)"
tar -C "$repo" --no-recursion -cf - -T - <<<"$sources" | tar -C "$context" -xf -
cp "$repo/Directory.Build.props" "$repo/global.json" "$repo/nuget.config" "$repo/README.md" "$repo/LICENSE" \
  "$repo/.dockerignore" "$context/"
mkdir "$context/demo"
cp "$repo/demo/Directory.Build.props" "$repo/demo/Directory.Build.targets" "$repo/demo/ApiLiteDemo.csproj" \
  "$probe"/*.cs "$context/demo/"
if grep -rqw 'GrpcAttribute' "$context/src/Neemle.ApiLite.Runtime"; then
  rm "$context/demo/GrpcAttribute.cs"
fi

build=(docker build --progress=plain --no-cache-filter build -f "$repo/docker/demo/Dockerfile" --iidfile "$image_id"
  -t "$tag" "$context")
echo "+ ${build[*]}"
status=0
"${build[@]}" > "$log" 2>&1 || status=$?
cat "$log"
warnings="$(grep -cE 'IL[23][0-9]{3}' "$log" || true)"
echo "run.sh: docker build exit $status, IL2xxx/IL3xxx lines: $warnings"
[ "$status" -eq 0 ] && [ "$warnings" -eq 0 ] || exit 1
bash "$repo/tests/AotValidationProbe/warnings.sh" "$log" || exit 1

output="$(docker run --rm --network none --no-healthcheck "$(cat "$image_id")" 2>&1)" || status=$?
echo "$output"
[ "$status" -eq 0 ] || { echo "run.sh: the probe exited $status" >&2; exit 1; }
failures=0
for file in $(cd "$probe" && printf '%s\n' *.cs OperationCall.cs | sort -u); do
  name="${file%.cs}"
  case "$name" in Program | GrpcAttribute) continue ;; esac
  grep -qxF "probe $name: ok" <<<"$output" ||
    { echo "run.sh: $name.cs ran no probe" >&2; failures=$((failures + 1)); }
done
echo "run.sh: $failures probe file(s) without a passing probe"
[ "$failures" -eq 0 ]
