#!/usr/bin/env bash
# The SBOM of the integration stage (APIL-187): the CycloneDX .NET tool is installed from a package whose SHA512 and
# size were checked first, then run on the library project. Called by docker/test/stage.sh inside the test container.
#
#   sbom.sh verify <file> <sha512-base64> <size>   exit 0 when the file has both, 3 (refused) when not
#   sbom.sh fetch <tool dir>                       download the pinned package, verify it against the pins below
#   sbom.sh install <tool dir>                     verify it again, then install the tool from that file alone
#   sbom.sh generate <tool dir> <results dir>      run the tool; the SBOM file must exist and not be empty
#
# SBOM_NUPKG_URL replaces the download address only (the shell test serves a file); the pins cannot be replaced.
set -euo pipefail

readonly version="6.3.1"
readonly pinned_sha512="xp1Mt3tEQAdSitoVwU3Ff3+HPD6BzfCNt5DBZM16Jqtv2mN5CsgL45ffBE3Gft9OZHIvYdmrvsQO0hOO1wI7yQ=="
readonly pinned_size=9497074
readonly nupkg="CycloneDX.$version.nupkg"
readonly source_url="https://api.nuget.org/v3-flatcontainer/cyclonedx/$version/cyclonedx.$version.nupkg"
readonly project="src/Neemle.ApiLite/Neemle.ApiLite.csproj"
readonly sbom_file="Neemle.ApiLite.cdx.json"

usage() {
  echo "usage: sbom.sh <verify <file> <sha512-base64> <size>|fetch <dir>|install <dir>|generate <dir> <results>>" >&2
  exit 2
}

refuse() {
  echo "sbom.sh: refused: $*" >&2
  exit 3
}

verify() {
  local file="$1" want_sha512="$2" want_size="$3" size sha512
  [ -f "$file" ] || refuse "no such file: $file"
  size="$(wc -c < "$file" | tr -d ' ')"
  [ "$size" = "$want_size" ] || refuse "size of $nupkg is $size bytes, pinned $want_size"
  sha512="$(openssl dgst -sha512 -binary "$file" | openssl base64 -A)"
  [ "$sha512" = "$want_sha512" ] || refuse "SHA512 of $nupkg is $sha512, pinned $want_sha512"
  echo "sbom.sh: $nupkg: size $size and SHA512 match the pins"
}

download=""
drop_download() {
  if [ -n "$download" ]; then rm -f "$download"; fi
}

fetch() {
  local feed="$1/feed"
  mkdir -p "$feed"
  download="$(mktemp "$feed/download.XXXXXX")"
  trap drop_download EXIT
  curl --fail --silent --show-error --location --proto-redir '=https' --retry 3 --output "$download" \
    "${SBOM_NUPKG_URL:-$source_url}"
  verify "$download" "$pinned_sha512" "$pinned_size"
  mv "$download" "$feed/$nupkg"
}

install() {
  local dir="$1" feed="$1/feed"
  verify "$feed/$nupkg" "$pinned_sha512" "$pinned_size"
  printf '<configuration><packageSources><clear /><add key="verified" value="%s" /></packageSources>' "$feed" \
    > "$dir/nuget.config"
  printf '</configuration>\n' >> "$dir/nuget.config"
  NUGET_PACKAGES="$dir/packages" dotnet tool install CycloneDX --version "$version" --tool-path "$dir/bin" \
    --configfile "$dir/nuget.config"
}

generate() {
  local sbom="$2/$sbom_file"
  rm -f "$sbom"
  "$1/bin/dotnet-CycloneDX" "$project" -F Json -o "$2" -fn "$sbom_file" --disable-package-restore
  [ -s "$sbom" ] || refuse "the SBOM $sbom is missing or empty"
  echo "sbom.sh: $sbom written"
}

case "${1:-}:$#" in
  verify:4) verify "$2" "$3" "$4" ;;
  fetch:2) fetch "$2" ;;
  install:2) install "$2" ;;
  generate:3) generate "$2" "$3" ;;
  *) usage ;;
esac
