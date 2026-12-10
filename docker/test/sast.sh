#!/usr/bin/env bash
# Stage sast (docs/testing.md "SAST"): static application security testing of the first-party C# with the CodeQL CLI,
# run by docker/test/stage.sh inside the test container as steps of the stage. The CLI comes as the language-complete
# bundle of a pinned release of github/codeql-action; its size and SHA-256 are pinned here and verified before it is
# unpacked, as docker/test/sbom.sh does for CycloneDX. Nothing is added to a shipped assembly or to a package: the tool
# runs out of tree, in the test container.
#
#   sast.sh verify <file> <sha256> <size>   the file has that size and that SHA-256, or the script refuses
#   sast.sh fetch <cache dir>               download the bundle into <cache dir> and verify it (an earlier verified
#                                           download stays)
#   sast.sh install <cache dir>             verify the download again and unpack it into <cache dir>/bundle
#   sast.sh planted <cache dir> <results>   scan the planted sources (planted-sources.sh) and require every rule class
#   sast.sh scan <cache dir> <results>      scan the repository's first-party source, hold it to the scope floor and the
#                                           severity floor, and write sast-evidence.txt
#
# The planted scan and the real scan run the same CLI with the same suite and the same flags (analyze_tree), so a class
# that fires on its plant fired under the configuration that scanned the code. Exit status: 0 passed, 1 the gate refused
# (a rule class did not fire, the scope is short, a result is at the floor), 2 usage, 3 refused (a pin did not match,
# or a file the gate needs is missing).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
readonly here repo

# The pinned bundle: github/codeql-action release codeql-bundle-v2.27.6 (CodeQL CLI 2.27.6). The digests are the ones
# the release lists for each asset.
readonly release="codeql-bundle-v2.27.6"
readonly security="$here/security"
# The suite: the shipped security-extended suite, imported whole, plus the secret queries it leaves out
# (security/csharp-sast.qls).
readonly suite="$security/csharp-sast.qls"

# The names (at any depth) the scan copy leaves out: caches, results and build output hold no first-party source.
readonly excluded_names=(.git .dev-data .dev-temp artifacts bin obj)

usage() {
  echo "usage: sast.sh <verify <file> <sha256> <size>|fetch <dir>|install <dir>|planted <dir> <results>|" \
    "scan <dir> <results>>" >&2
  exit 2
}

refuse() {
  echo "sast.sh: refused: $*" >&2
  exit 3
}

# pin_for_machine: sets $asset, $pinned_sha256 and $pinned_size for the machine this runs on.
pin_for_machine() {
  case "$(uname -m)" in
    x86_64)
      asset="codeql-bundle-linux64.tar.gz"
      pinned_size=696152722
      pinned_sha256="89824352b54c92eaff54dfcd27cfada6cb579a4c09d6668eba01a32d5a63745d"
      ;;
    aarch64 | arm64)
      asset="codeql-bundle-linux-arm64.tar.gz"
      pinned_size=678627791
      pinned_sha256="b582b902bf31528a2dcb35b6dbdad58287cefb0f02f33dcc0ccdfd1b3f80a581"
      ;;
    *) refuse "no pinned CodeQL bundle for $(uname -m)" ;;
  esac
}

verify() {
  local file="$1" want_sha256="$2" want_size="$3" size sha256
  [ -f "$file" ] || refuse "no such file: $file"
  size="$(wc -c < "$file" | tr -d ' ')"
  [ "$size" = "$want_size" ] || refuse "size of ${file##*/} is $size bytes, pinned $want_size"
  sha256="$(sha256sum "$file")"
  sha256="${sha256%% *}"
  [ "$sha256" = "$want_sha256" ] || refuse "SHA256 of ${file##*/} is $sha256, pinned $want_sha256"
  echo "sast.sh: ${file##*/}: size $size and SHA256 match the pins"
}

download=""
drop_download() {
  if [ -n "$download" ]; then rm -f "$download"; fi
}

fetch() {
  local cache="$1"
  pin_for_machine
  mkdir -p "$cache"
  if [ -f "$cache/$asset" ] && verify "$cache/$asset" "$pinned_sha256" "$pinned_size" 2> /dev/null; then
    echo "sast.sh: $asset is already in $cache and verified"
    return 0
  fi
  download="$(mktemp "$cache/download.XXXXXX")"
  trap drop_download EXIT
  curl --fail --silent --show-error --location --proto-redir '=https' --retry 3 --max-time 1200 --output "$download" \
    "${SAST_BUNDLE_URL:-https://github.com/github/codeql-action/releases/download/$release/$asset}"
  verify "$download" "$pinned_sha256" "$pinned_size"
  mv "$download" "$cache/$asset"
}

install() {
  local cache="$1"
  pin_for_machine
  verify "$cache/$asset" "$pinned_sha256" "$pinned_size"
  rm -rf "$cache/bundle"
  mkdir -p "$cache/bundle"
  tar -xzf "$cache/$asset" -C "$cache/bundle"
  [ -x "$cache/bundle/codeql/codeql" ] || refuse "the bundle holds no codeql/codeql executable"
  "$cache/bundle/codeql/codeql" version --format=terse
}

# analyze_tree <source root> <database> <sarif>: the one way both scans run the CLI.
analyze_tree() {
  local codeql="$CODEQL_BIN"
  "$codeql" database create "$2" --language=csharp --build-mode=none --source-root="$1" --overwrite --threads=0
  "$codeql" database analyze "$2" "$suite" --format=sarif-latest --output="$3" --threads=0
  [ -s "$3" ] || refuse "the analysis wrote no SARIF file: $3"
}

use_bundle() {
  CODEQL_BIN="$1/bundle/codeql/codeql"
  [ -x "$CODEQL_BIN" ] || refuse "no CodeQL CLI at $CODEQL_BIN (run install first)"
}

planted() {
  local results="$2" plant="$2/planted"
  use_bundle "$1"
  rm -rf "$plant" "$results/planted-db"
  mkdir -p "$plant"
  bash "$security/planted-sources.sh" "$plant"
  analyze_tree "$plant" "$results/planted-db" "$results/planted.sarif"
  bash "$security/sarif-gate.sh" classes "$security/sast-classes.tsv" "$results/planted.sarif" \
    | tee "$results/rule-classes.txt"
}

# scan_tree <results>: a copy of the repository without the folders named in $excluded_names, which is what the database
# is made from, so that the scan sees the first-party source and nothing the stages left beside it.
scan_tree() {
  local tree="$1/scan-src" name args=()
  rm -rf "$tree"
  mkdir -p "$tree"
  for name in "${excluded_names[@]}"; do args+=("--exclude=$name"); done
  tar -C "$repo" "${args[@]}" -cf - . | tar -C "$tree" -xf -
}

scan() {
  local results="$2" tree="$2/scan-src"
  use_bundle "$1"
  scan_tree "$results"
  analyze_tree "$tree" "$results/scan-db" "$results/sast.sarif"
  bash "$security/scope-check.sh" "$results/sast.sarif" "$repo" | tee "$results/scope.txt"
  write_evidence "$results"
  bash "$security/sarif-gate.sh" gate "$results/sast.sarif" | tee "$results/sast-results.txt"
}

write_evidence() {
  local results="$1"
  pin_for_machine
  [ -s "$results/rule-classes.txt" ] || refuse "no rule-classes.txt: the planted scan did not run before this one"
  {
    echo "SAST evidence (section 801.1 SAST), written by docker/test/sast.sh"
    echo "tool: CodeQL CLI, bundle $release ($asset, SHA256 $pinned_sha256)"
    bash "$security/sarif-gate.sh" info "$results/sast.sarif" | sed 's/^/sarif: /'
    echo "suite: docker/test/security/csharp-sast.qls = codeql/csharp-queries security-extended (imported whole)"
    echo "  + cs/hardcoded-credentials, cs/hardcoded-connection-string-credentials, cs/hardcoded-key"
    echo "config: language csharp, build mode none, threat models: the CLI default (remote), threads: all"
    cat "$results/scope.txt"
    echo "exclusions: ${excluded_names[*]} (names at any depth: caches, results, build output; no first-party source)"
    echo "severity mapping: a result at SARIF level error, or with no level its rule can give, fails the stage;"
    echo "  levels warning and note are listed in sast-results.txt and do not fail it"
    echo "rule classes that ran on their plants (planted scan, same CLI, suite and flags):"
    sed 's/^/  /' "$results/rule-classes.txt"
  } > "$results/sast-evidence.txt"
}

case "${1:-}:$#" in
  verify:4) verify "$2" "$3" "$4" ;;
  fetch:2) fetch "$2" ;;
  install:2) install "$2" ;;
  planted:3) planted "$2" "$3" ;;
  scan:3) scan "$2" "$3" ;;
  *) usage ;;
esac
