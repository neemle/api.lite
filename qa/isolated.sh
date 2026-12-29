#!/usr/bin/env bash
# THROWAWAY (APIL-219): as qa/test.sh, with no network and no mounted secret (section 803.6, the first run).
set -euo pipefail
tree="$(cd "$1" && pwd)"
shift
docker run --rm --network none --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home -v "$tree:/src" -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "$*"
