#!/usr/bin/env bash
set -euo pipefail
if [ "$#" -eq 1 ]; then
  git apply ".github/mutants/$1.patch"
  trap 'git apply -R ".github/mutants/'"$1"'.patch"' EXIT
  git diff --stat
fi
mkdir -p .dev-temp/home
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home -v "$PWD:/src" -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj -c Release \
  --logger "console;verbosity=minimal" --filter "$FILTER"
