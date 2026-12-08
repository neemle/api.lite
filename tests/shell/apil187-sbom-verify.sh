#!/usr/bin/env bash
# Provenance: APIL-187, the CycloneDX tool is verified before it is installed.
# docker/test/sbom.sh verifies the tool's package against a pinned SHA512 and size: a right file is accepted
# and a wrong one refused (exit 3, a message of its own) by exit status; fetch, install and generate stop at the
# refusal, so the tool is neither installed nor run; the stage's integration case reaches sbom.sh after the pack
# step; an SBOM that is missing or empty fails generate. A fixture file stands in for the package, functions stand in
# for curl and dotnet: nothing here uses the network.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
sbom="$repo/docker/test/sbom.sh"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# expect <label> <exit status> <text the output holds>, then the command.
expect() {
  local label="$1" want="$2" text="$3" status=0
  shift 3
  "$@" > "$fixture/out.log" 2>&1 || status=$?
  [ "$status" -eq "$want" ] || fail "$label: exit $status, not $want: $(cat "$fixture/out.log")"
  if [ -n "$text" ]; then
    grep -qF -- "$text" "$fixture/out.log" || fail "$label: output lacks '$text': $(cat "$fixture/out.log")"
  fi
}

# The SHA512 (base64) and the size of the three bytes "abc", from the standard's test vector.
abc_sha='3a81oZNherrMQXNJriBBMRLm+k6JqX6iCp7u5ktV05ohkpkqJ0/BqDa6PCOj/uu9RU1EI2Q86A4qmslPpUyknw=='
printf 'abc' > "$fixture/right.nupkg"
printf 'abd' > "$fixture/wrong.nupkg"

expect "right file" 0 "" bash "$sbom" verify "$fixture/right.nupkg" "$abc_sha" 3
changed="${abc_sha/3a81/3a82}"
expect "one character of the hash changed" 3 "SHA512" bash "$sbom" verify "$fixture/right.nupkg" "$changed" 3
expect "a file of the same size, other bytes" 3 "SHA512" bash "$sbom" verify "$fixture/wrong.nupkg" "$abc_sha" 3
expect "wrong size" 3 "size" bash "$sbom" verify "$fixture/right.nupkg" "$abc_sha" 4
expect "no such file" 3 "no such file" bash "$sbom" verify "$fixture/none.nupkg" "$abc_sha" 3
expect "no subcommand" 2 "usage" bash "$sbom"

# A fetch that returns a wrong file: refused before anything is kept as the tool's package.
tool="$fixture/tool"
mkdir -p "$tool"
expect "fetch of a wrong file" 3 "refused" env SBOM_NUPKG_URL="file://$fixture/wrong.nupkg" bash "$sbom" fetch "$tool"
[ -z "$(ls -A "$tool/feed")" ] || fail "fetch of a wrong file left files behind: $(ls -A "$tool/feed")"

# install: a wrong package in the folder is refused and dotnet is never started.
export SBOM_TEST_DOTNET_CALLED="$fixture/dotnet-called"
dotnet() { printf '%s\n' "$*" >> "$SBOM_TEST_DOTNET_CALLED"; }
export -f dotnet
cp "$fixture/wrong.nupkg" "$tool/feed/CycloneDX.6.3.1.nupkg"
expect "install of a wrong file" 3 "refused" bash "$sbom" install "$tool"
[ ! -e "$SBOM_TEST_DOTNET_CALLED" ] || fail "install of a wrong file started dotnet: $(cat "$SBOM_TEST_DOTNET_CALLED")"
unset -f dotnet

# generate: the tool stands in as a script that writes the SBOM, an empty one or none.
mkdir -p "$tool/bin" "$fixture/results" "$fixture/src"
cat > "$tool/bin/dotnet-CycloneDX" << 'EOF'
#!/usr/bin/env bash
out="" name=""
while [ "$#" -gt 0 ]; do
  case "$1" in -o) out="$2" ;; -fn) name="$2" ;; esac
  shift
done
case "$SBOM_TEST_TOOL_MODE" in
  full) printf '{"bomFormat":"CycloneDX"}\n' > "$out/$name" ;;
  empty) : > "$out/$name" ;;
  none) ;;
  fails) exit 5 ;;
esac
EOF
chmod +x "$tool/bin/dotnet-CycloneDX"
export SBOM_TEST_TOOL_MODE
SBOM_TEST_TOOL_MODE=full
expect "an SBOM written" 0 "" bash "$sbom" generate "$tool" "$fixture/results"
[ -s "$fixture/results/Neemle.ApiLite.cdx.json" ] || fail "the SBOM is not where the stage's results are"
for mode in empty none; do
  rm -f "$fixture/results/Neemle.ApiLite.cdx.json"
  SBOM_TEST_TOOL_MODE="$mode"
  expect "an SBOM that is $mode" 3 "SBOM" bash "$sbom" generate "$tool" "$fixture/results"
done
SBOM_TEST_TOOL_MODE=fails
expect "a tool that fails" 5 "" bash "$sbom" generate "$tool" "$fixture/results"

# The stage: the integration case runs sbom.sh after the pack step and stops at its refusal, before the install.
mkdir -p "$fixture/stage/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$sbom" "$fixture/stage/docker/test/"
stage_sh="$fixture/stage/docker/test/stage.sh"
export SBOM_TEST_CALLS="$fixture/calls"
dotnet() { printf 'dotnet %s\n' "$*" >> "$SBOM_TEST_CALLS"; printf 'demo ok\n'; }
curl() {
  local out=""
  while [ "$#" -gt 0 ]; do
    if [ "$1" = --output ]; then out="$2"; fi
    shift
  done
  printf 'abd' > "$out"
}
export -f dotnet curl
bash "$stage_sh" prepare integration > /dev/null 2>&1 || fail "prepare integration failed"
expect "stage with a wrong download" 3 "sbom-fetch: FAILED" bash "$stage_sh" run integration
grep -q '^dotnet pack ' "$SBOM_TEST_CALLS" || fail "the stage did not reach the pack step"
if grep -q 'dotnet tool' "$SBOM_TEST_CALLS"; then fail "the tool was installed after a refusal"; fi
if grep -qi cyclonedx "$SBOM_TEST_CALLS"; then fail "the tool was run after a refusal"; fi
[ -s "$fixture/stage/.dev-temp/test-results/integration/sbom-fetch.log" ] || fail "no log of the refused step"

[ "$failures" -eq 0 ]
echo "PASS apil187-sbom-verify: the CycloneDX package is verified before the install, and the SBOM must exist"
