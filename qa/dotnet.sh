#!/usr/bin/env bash
# THROWAWAY (APIL-220 QA): dotnet inside the SDK container, on one tree. $1 is the tree, the rest is the command.
set -euo pipefail
tree="$(cd "$1" && pwd)"
shift
mkdir -p "$tree/.dev-temp/home"
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home -v "$tree:/src" -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c "$*"
