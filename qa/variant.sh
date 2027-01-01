#!/usr/bin/env bash
set -euo pipefail

readonly probe=tests/AotProtocolProbe
readonly gen=src/Neemle.ApiLite.Generator/Protocols
readonly result=src/Neemle.ApiLite.Runtime/Protocols/CallResult.cs
marker() {
  printf '%s\n' 'namespace Neemle.ApiLite;' '' '[AttributeUsage(AttributeTargets.Method)]' \
    'public sealed class GrpcAttribute : Attribute;' > src/Neemle.ApiLite.Runtime/Grpc/GrpcAttribute.cs
}
plant_result() {
  sed -i "s/Status { get; } = status;/Status { get; } = $1 ? status : CallStatus.Internal;/" "$result"
  grep -qF "$1" "$result"
}
case "$1" in
  control) ;;
  runtime-trim) plant_result 'System.Type.GetType(status.ToString()) is null' ;;
  runtime-aot) plant_result 'System.Array.CreateInstance(status.GetType(), 1).Length == 1' ;;
  action-aot)
    sed -i 's/ct.CanBeCanceled ?/ct.CanBeCanceled \&\& Array.CreateInstance(ct.GetType(), 1).Length == 1 ?/' \
      "$probe/OperationCall.cs"
    grep -qF 'Array.CreateInstance' "$probe/OperationCall.cs"
    ;;
  wrong-token)
    sed -i 's/Enumerable.Repeat(Cs.Id("__ct")/Enumerable.Repeat(EndpointEmit.Ctx.Member("RequestAborted")/' \
      "$gen/OperationCall/OperationCallAction.cs"
    grep -qF RequestAborted "$gen/OperationCall/OperationCallAction.cs"
    ;;
  no-call)
    sed -i '/^        RegisterOperationCalls(context, bindings, grpc, soap);$/d' "$gen/ProtocolGenerator.cs"
    ! grep -qF 'RegisterOperationCalls(context, bindings, grpc, soap);' "$gen/ProtocolGenerator.cs"
    ;;
  grpc-added) cp qa/Grpc.cs "$probe/Grpc.cs" ;;
  grpc-added-marker) cp qa/Grpc.cs "$probe/Grpc.cs" && marker ;;
  *) exit 2 ;;
esac
git status --short
git diff
