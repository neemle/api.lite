#!/usr/bin/env bash
# Provenance (section 3.3): APIL-228, section 803 FULL pass, round 1 (Security). The source below this header is
# the reviewer's, unchanged.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
gate="$repo/tests/AotValidationProbe/warnings.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

cat > "$work/log" <<'LOG'
#10 [build 5/6] RUN dotnet pack x.csproj && dotnet publish demo/ApiLiteDemo.csproj -o /out
#10 28.57 /src/native/config.c(1,2): warning G12345678: warning NU1903: unsafe configuration [-W#warnings] [/src/demo/ApiLiteDemo.csproj]
#10 67.93   ApiLiteDemo -> /out/
#10 DONE 68.1s
LOG

if bash "$gate" "$work/log"; then
  echo "FAIL: gate accepted a native compiler warning" >&2
  exit 1
fi

echo "PASS: gate refused the native compiler warning"
