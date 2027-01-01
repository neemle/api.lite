set -euo pipefail

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/repo/tests" "$work/bin"
cd "$work/repo"
cp -R /src/tests/AotProtocolProbe tests/
cp -R /src/tests/AotValidationProbe tests/
cp -R /src/src /src/demo .
cp /src/{Directory.Build.props,global.json,nuget.config,README.md,LICENSE,.dockerignore} .

cat > "tests/AotProtocolProbe/WebSocket Handshake.cs" <<'EOF'
using System.Runtime.CompilerServices;

namespace AotProtocolProbe;

internal static class WebSocketHandshake
{
    [ModuleInitializer]
    internal static void Register() => Probes.Add(RunAsync);

    private static Task RunAsync() => Task.CompletedTask;
}
EOF

cat > "$work/bin/docker" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail

case "$1" in
  build)
    context="${!#}"
    while [ "$1" != --iidfile ]; do shift; done
    printf '%s\n' sha256:123 > "$2"
    printf '%s\n' "$context" > "$STATE"
    printf '%s\n' '#8 [build 5/6] RUN dotnet pack src && dotnet publish demo/ApiLiteDemo.csproj'
    printf '%s\n' '#8 12.345   ApiLiteDemo -> /out/'
    ;;
  run)
    context="$(cat "$STATE")"
    for source in "$context"/demo/*.cs; do
      name="$(basename "$source" .cs)"
      case "$name" in Program | GrpcAttribute) continue ;; esac
      printf 'probe %s: ok\n' "$name"
    done
    ;;
  image)
    ;;
  *)
    exit 2
    ;;
esac
EOF

chmod +x "$work/bin/docker"
export PATH="$work/bin:$PATH"
export STATE="$work/context-path"

bash tests/AotProtocolProbe/run.sh
