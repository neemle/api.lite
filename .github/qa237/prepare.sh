#!/usr/bin/env bash
# usage: prepare.sh <repo to take src and demo from> <empty context folder> <with-routes: yes|no>
set -euo pipefail
from="$1"
context="$2"
routes="$3"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
mkdir -p "$context"
(cd "$from" && tar --exclude='*/bin' --exclude='*/obj' -cf - src demo Directory.Build.props global.json \
  nuget.config README.md LICENSE .dockerignore) | tar -C "$context" -xf -
cp "$here/QaProbe.cs" "$context/demo/QaProbe.cs"
sed -i 's#</Project>#  <PropertyGroup>\n    <ApiLiteActorEnter>global::ApiLiteDemo.QaScope.Enter</ApiLiteActorEnter>\n    <ApiLiteUniqueViolationCatch>catch (global::ApiLiteDemo.QaDuplicate)</ApiLiteUniqueViolationCatch>\n  </PropertyGroup>\n</Project>#' \
  "$context/demo/Directory.Build.props"
if [ "$routes" = yes ]; then
  cp "$here/QaRoutes.cs" "$context/demo/QaRoutes.cs"
  sed -i 's#^app\.MapApiLite();#app.MapApiLite();\nQaRoutes.Map(app);#' "$context/demo/Program.cs"
  grep -q '^QaRoutes.Map(app);' "$context/demo/Program.cs"
fi
