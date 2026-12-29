#!/usr/bin/env bash
# Provenance (section 3.3): APIL-227, section 803 FULL pass, round 1, finding F2 (Security). The source below this
# header is the reviewer's, unchanged.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
policy="$repo/tests/shell/apil17-demo-image-policy.sh"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/docker/demo" "$work/docker/test"

cp "$repo/docker/demo/Dockerfile" "$work/docker/demo/"
cp "$repo/docker/test/Dockerfile" "$work/docker/test/"
cp "$repo/.dockerignore" "$repo/docker-compose.yml" \
   "$repo/.env" "$work/"

bash "$policy" "$work"

file="$work/docker/demo/Dockerfile"

sed -i \
  -e 's/ -p:StaticOpenSslLinking=true//g' \
  -e '/^RUN dotnet pack /s/ -m:1/ -p:StaticOpenSslLinking=true -m:1/' \
  "$file"

grep -q '^RUN dotnet pack .*StaticOpenSslLinking=true' "$file"

if bash "$policy" "$work" >"$work/result" 2>&1; then
  echo "FAIL: policy accepted OpenSSL linking on pack alone"
  exit 1
fi

grep -qF 'StaticOpenSslLinking=true' "$work/result" || {
  cat "$work/result" >&2
  echo "FAIL: mutant rejected for an unrelated reason"
  exit 1
}

echo "PASS: misplaced linking property rejected"
