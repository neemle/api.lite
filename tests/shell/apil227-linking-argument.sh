#!/usr/bin/env bash
# Provenance (section 3.3): APIL-227, section 803 FULL pass, round 2, finding F5 (Security). The source below this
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
  's/ -p:StaticOpenSslLinking=true/ -p:BuildNotes=-p:StaticOpenSslLinking=true/g' \
  "$file"

grep -qF -- ' -p:BuildNotes=-p:StaticOpenSslLinking=true' "$file"

if grep -qE -- '(^|[[:space:]])-p:StaticOpenSslLinking=true([[:space:]]|$)' \
    "$file"; then
  echo "ERROR: mutation retained the linking argument"
  exit 2
fi

if bash "$policy" "$work" >"$work/result" 2>&1; then
  echo "FAIL: policy accepted linking text inside another property"
  exit 1
fi

grep -qF 'StaticOpenSslLinking=true' "$work/result" || {
  cat "$work/result" >&2
  echo "FAIL: mutant rejected for an unrelated reason"
  exit 1
}

echo "PASS: linking text inside another property rejected"
