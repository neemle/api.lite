#!/usr/bin/env bash
set -uo pipefail

readonly tests="r1-missing-operation r1-runtime-marker r2-retired-placeholder"
marker() {
  printf '%s\n' 'namespace Neemle.ApiLite;' '' '[AttributeUsage(AttributeTargets.Method)]' \
    'public sealed class GrpcAttribute : Attribute;' > src/Neemle.ApiLite.Runtime/Grpc/GrpcAttribute.cs
}
retire() {
  rm tests/AotProtocolProbe/GrpcAttribute.cs
  marker
}
line_marker() { sed -i 's/grep -rqzwE/grep -rqwE/' tests/AotProtocolProbe/run.sh; }
for variant in head no-require line-marker plain-rm added-grpc retired retired-line-marker retired-original-rm; do
  git checkout -q -- .
  git clean -qfd tests src
  case "$variant" in
    no-require) sed -i '/^require OperationCall$/d' tests/AotProtocolProbe/run.sh ;;
    line-marker) line_marker ;;
    plain-rm) sed -i 's|rm -f "$context/demo/GrpcAttribute.cs"|rm "$context/demo/GrpcAttribute.cs"|' \
      tests/AotProtocolProbe/run.sh ;;
    added-grpc) cp qa/Grpc.cs tests/AotProtocolProbe/Grpc.cs ;;
    retired) retire ;;
    retired-line-marker) retire && line_marker ;;
    retired-original-rm) retire && sed -i 's|^rm -f tests/|rm tests/|' tests/shell/apil274-review-r2-retired-placeholder.sh ;;
  esac
  echo "=== variant $variant"
  git status --short
  for name in $tests; do
    code=0
    docker run --rm --network none --user 1000:1000 --workdir /src --mount "type=bind,src=$PWD,dst=/src,readonly" \
      mcr.microsoft.com/dotnet/sdk:10.0 bash "/src/tests/shell/apil274-review-$name.sh" > /tmp/out.log 2>&1 || code=$?
    echo "RESULT $variant $name exit=$code"
    grep -E 'run\.sh: |accepted a publish|consumer still|placeholder was staged|rm: |No such' /tmp/out.log | tail -n 4
  done
done
