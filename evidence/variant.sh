#!/usr/bin/env bash
set -euo pipefail

readonly probe=tests/AotProtocolProbe
readonly call=src/Neemle.ApiLite.Generator/Protocols/OperationCall/OperationCallAction.cs
case "$1" in
  control) ;;
  added-file)
    printf '%s\n' 'using System.Runtime.CompilerServices;' '' 'namespace AotProtocolProbe;' '' \
      'internal static class Second' '{' '    [ModuleInitializer]' \
      '    internal static void Register() => Probes.Add(() => Task.CompletedTask);' '}' > "$probe/Second.cs"
    ;;
  shipped-marker)
    printf '%s\n' 'namespace Neemle.ApiLite;' '' '[AttributeUsage(AttributeTargets.Method)]' \
      'public sealed class GrpcAttribute : Attribute;' > src/Neemle.ApiLite.Runtime/GrpcAttribute.cs
    ;;
  silent-file)
    printf '%s\n' 'namespace AotProtocolProbe;' '' 'internal static class Silent;' > "$probe/Silent.cs"
    ;;
  planted-generated)
    planted='Cs.Var("__planted", Cs.RawExpression("global::System.Type.GetType")'
    planted+='.Call(EndpointEmit.Ctx.Member("TraceIdentifier"))), '
    sed -i "s/return \[EndpointEmit.Controller(action)/return [${planted}EndpointEmit.Controller(action)/" "$call"
    grep -qF '__planted' "$call"
    ;;
  planted-action)
    sed -i 's/ct.CanBeCanceled ?/ct.CanBeCanceled \&\& Type.GetType(Environment.ProcessPath!) is null ?/' \
      "$probe/OperationCall.cs"
    grep -qF 'Type.GetType' "$probe/OperationCall.cs"
    ;;
  *) exit 2 ;;
esac
git status --short
git diff
