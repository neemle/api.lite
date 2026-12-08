#!/usr/bin/env bash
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

expect() {
  local label="$1" want="$2" text="$3" status=0
  shift 3
  "$@" > "$fixture/out.log" 2>&1 || status=$?
  [ "$status" -eq "$want" ] || fail "$label: exit $status, not $want: $(cat "$fixture/out.log")"
  if [ -n "$text" ]; then
    grep -qF -- "$text" "$fixture/out.log" || fail "$label: output lacks '$text': $(cat "$fixture/out.log")"
  fi
}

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

tool="$fixture/tool"
mkdir -p "$tool"
expect "fetch of a wrong file" 3 "refused" env SBOM_NUPKG_URL="file://$fixture/wrong.nupkg" bash "$sbom" fetch "$tool"
[ -z "$(ls -A "$tool/feed")" ] || fail "fetch of a wrong file left files behind: $(ls -A "$tool/feed")"

export SBOM_TEST_DOTNET_CALLED="$fixture/dotnet-called"
dotnet() { printf '%s\n' "$*" >> "$SBOM_TEST_DOTNET_CALLED"; }
export -f dotnet
cp "$fixture/wrong.nupkg" "$tool/feed/CycloneDX.6.3.1.nupkg"
expect "install of a wrong file" 3 "refused" bash "$sbom" install "$tool"
[ ! -e "$SBOM_TEST_DOTNET_CALLED" ] || fail "install of a wrong file started dotnet: $(cat "$SBOM_TEST_DOTNET_CALLED")"
unset -f dotnet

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
for mode in none empty; do
  SBOM_TEST_TOOL_MODE="$mode"
  expect "an SBOM that is $mode" 3 "SBOM" bash "$sbom" generate "$tool" "$fixture/results"
done
SBOM_TEST_TOOL_MODE=fails
expect "a tool that fails" 5 "" bash "$sbom" generate "$tool" "$fixture/results"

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

sums="$fixture/sums"
mkdir -p "$sums/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$sums/docker/test/"
printf '#!/usr/bin/env bash\nexit 0\n' > "$sums/docker/test/sbom.sh"
nupkg="$sums/artifacts/Neemle.ApiLite.1.0.0.nupkg"
results="$sums/.dev-temp/test-results/integration"
dotnet() {
  printf 'dotnet %s\n' "$*" >> "$SBOM_TEST_CALLS"
  if [ "$1" = pack ] && [ "${SBOM_TEST_PACK:-one}" = one ]; then
    printf 'package' > artifacts/Neemle.ApiLite.1.0.0.nupkg
  fi
  printf 'demo ok\n'
}
export -f dotnet
run_integration() {
  bash "$sums/docker/test/stage.sh" prepare integration > /dev/null 2>&1 || fail "prepare integration failed"
  expect "$@" bash "$sums/docker/test/stage.sh" run integration
}

export SBOM_TEST_PACK=one
run_integration "stage with a package" 0 "integration: PASS"
expected="$(printf 'package' | sha256sum | cut -d ' ' -f 1)"
sums_file="$results/SHA256SUMS"
grep -q "^$expected  artifacts/Neemle.ApiLite.1.0.0.nupkg\$" "$sums_file" || fail "SHA256SUMS: $(cat "$sums_file")"
(cd "$sums" && sha256sum -c ".dev-temp/test-results/integration/SHA256SUMS" > /dev/null) || fail "SHA256SUMS fails"
[ "$(wc -l < "$sums_file" | tr -d ' ')" = 1 ] || fail "SHA256SUMS lists more than the one package"

rm -f "$nupkg"
SBOM_TEST_PACK=none
run_integration "stage with no package" 1 "checksum: FAILED"
grep -q "no nupkg" "$results/checksum.log" || fail "no message that no package exists: $(cat "$results/checksum.log")"

SBOM_TEST_PACK=one
sha256sum() {
  command sha256sum "$@" || return
  if [ "$1" != -c ]; then printf 'x' >> "$nupkg"; fi
}
export -f sha256sum
export nupkg
run_integration "stage with a package changed after it was hashed" 1 "checksum: FAILED"
unset -f sha256sum

[ "$failures" -eq 0 ]
echo "PASS apil187-sbom-verify: the CycloneDX package is verified before the install, the SBOM must exist, and the" \
  "package's SHA256SUMS must verify"
