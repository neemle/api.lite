#!/usr/bin/env bash
# Runs inside the SDK container with the repository at /src and the base tree at /src/.dev-temp/base-src.
#  1. head, compiler mode and pre-compile Runner mode: every file of Neemle.ApiLite.Generator is the same.
#  2. base (origin/main) and head: every generated file but the operation calls is the same.
set -euo pipefail
export HOME=/tmp/home
mkdir -p "$HOME"
here=/src/.github/qa237

build() { # <tree> <name> <extra msbuild arguments...>
  local tree="$1" name="$2"
  shift 2
  local context=/tmp/ctx/$name
  bash "$here/prepare.sh" "$tree" "$context" no
  sed -e '/^\[McpToolHost\]$/d' -e '/^public partial class ValidatedHost : McpHost;$/d' \
    /src/tests/PackConsumer/ValidationBodies.cs > "$context/demo/ValidationBodies.cs"
  export NUGET_PACKAGES=/tmp/nuget/$name
  (cd "$context" && dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 > /tmp/$name.pack.log) \
    || { cat /tmp/$name.pack.log; exit 1; }
  (cd "$context" && dotnet build demo/ApiLiteDemo.csproj -c Release -p:TreatWarningsAsErrors=true \
    -p:WarningsNotAsErrors='NU1901%3BNU1902%3BNU1903%3BNU1904' "$@" > /tmp/$name.build.log) \
    || { cat /tmp/$name.build.log; exit 1; }
  grep -E 'Warn|Error' /tmp/$name.build.log | tail -3
}

build /src compiler -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=/tmp/out/compiler
build /src runner -p:ApiLitePreCompile=true
build /src/.dev-temp/base-src base -p:EmitCompilerGeneratedFiles=true -p:CompilerGeneratedFilesOutputPath=/tmp/out/base

compiler=/tmp/out/compiler/Neemle.ApiLite.Generator
base=/tmp/out/base/Neemle.ApiLite.Generator
runner="$(find /tmp/ctx/runner/demo/obj -type d -path '*/generated/Neemle.ApiLite.Generator' | head -1)"
echo "runner output: $runner"
echo "== compiler files"; (cd "$compiler" && find . -type f | sort)
echo "== runner files"; (cd "$runner" && find . -type f | sort)
echo "== operation calls"; find "$compiler" -name 'ApiLite.Operation.*' | wc -l
status=0
echo "== diff compiler runner"
diff -r "$compiler" "$runner" && echo "SAME compiler and runner" || status=1
echo "== diff base head (operation calls excluded)"
diff -r -x 'Neemle.ApiLite.Generator.ProtocolGenerator' "$base" "$compiler" && echo "SAME base and head" || status=1
echo "== base file count $(find "$base" -type f | wc -l), endpoints lines $(cat $(find "$compiler" -name 'ApiLite.Endpoints.g.cs') | wc -l)"
echo "== one operation call, masked"; cat "$(find "$compiler" -name 'ApiLite.Operation.QaController_Denied_*')"
echo "== one operation call, authorized"; cat "$(find "$compiler" -name 'ApiLite.Operation.QaController_Mine_*')"
exit "$status"
