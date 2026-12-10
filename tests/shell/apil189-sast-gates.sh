#!/usr/bin/env bash
# Provenance: APIL-189, stage sast (docker/test/sast.sh, docker/test/security).
# The gates of the SAST stage against canned input, and the stage's own plumbing against a fake CodeQL: the JSON reader
# refuses what is not JSON; the SARIF gate fails at a result of level error (its own, or the one its rule gives) and
# at a level it cannot resolve, and reads a file that is missing, truncated or without a run as unreadable, never as
# clean;
# the rule classes must fire on their plants; the scope check fails when a first-party file is not in the database; the
# bundle pin refuses one changed character of the hash and a wrong size; the planted scan and the real scan run the
# CLI with the same suite and flags; stage.sh runs fetch, install, planted and scan in that order and stops at the first
# that fails; run.sh runs the stage as prepare, sdk and run.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
security="$repo/docker/test/security"
samples="$security/samples"
gate="$security/sarif-gate.sh"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# expect <label> <exit status wanted> <text the output must hold, or empty> <command...>
expect() {
  local label="$1" want="$2" text="$3" status=0
  shift 3
  "$@" > "$fixture/out.log" 2>&1 || status=$?
  [ "$status" -eq "$want" ] || fail "$label: exit $status, not $want: $(cat "$fixture/out.log")"
  if [ -n "$text" ]; then
    grep -qF -- "$text" "$fixture/out.log" || fail "$label: output lacks '$text': $(cat "$fixture/out.log")"
  fi
}

flat() { LC_ALL=C awk -f "$security/jsonflat.awk"; }

# --- the JSON reader
printf '{"a":{"b.c":[1,"x\\"y",{}],"d":true},"e":[]}' | flat > "$fixture/flat.txt"
want="$(printf 'a.b%%2Ec.0\t1\na.b%%2Ec.1\tx\\"y\na.b%%2Ec.2\t{}\na.d\ttrue\ne\t[]')"
[ "$(cat "$fixture/flat.txt")" = "$want" ] || fail "jsonflat: $(cat "$fixture/flat.txt")"
for bad in '{"a":1,}' '{"a":1 "b":2}' '[1 2]' '{"a" 1}' '{} x' '' '{"a":"x' '{"a":01x}'; do
  case "$(printf '%s' "$bad" | flat)" in
    '!MALFORMED '*) ;;
    *) fail "jsonflat: accepted '$bad'" ;;
  esac
done
deep="$(printf '%.0s[' $(seq 1 101))1$(printf '%.0s]' $(seq 1 101))"
case "$(printf '%s' "$deep" | flat)" in '!MALFORMED nested'*) ;; *) fail "jsonflat: accepted nesting of 101" ;; esac

# --- the severity gate (M3: with the floor removed, the error samples pass and these go red)
expect "sample with a warning and a note" 0 "0 at the severity floor" bash "$gate" gate "$samples/scan-clean.sarif"
expect "no result at all" 0 "0 result(s)" bash "$gate" gate "$samples/scan-none.sarif"
expect "an error by its rule's level" 1 "FAILED: a result is at the severity floor" \
  bash "$gate" gate "$samples/scan-error-by-rule.sarif"
expect "an error by its own level" 1 "severity floor" bash "$gate" gate "$samples/scan-error-own-level.sarif"
expect "own level note over a rule at error" 0 "0 at the severity floor" \
  bash "$gate" gate "$samples/scan-own-level-overrides-rule.sarif"
expect "a result whose rule gives no level" 1 "severity floor" bash "$gate" gate "$samples/scan-unresolved.sarif"
expect "a file that does not exist" 3 "no such file" bash "$gate" gate "$fixture/none.sarif"
expect "a run list that is empty" 3 "holds no run of a tool" bash "$gate" gate "$samples/no-run.sarif"
printf '{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"CodeQL"}},"results":[' > "$fixture/cut.sarif"
expect "a truncated file" 3 "unreadable" bash "$gate" gate "$fixture/cut.sarif"
: > "$fixture/empty.sarif"
expect "an empty file" 3 "unreadable" bash "$gate" gate "$fixture/empty.sarif"
expect "no subcommand" 2 "usage" bash "$gate"
expect "the tool and its packs" 0 "pack	codeql/csharp-queries	1.11.2" bash "$gate" info "$samples/planted-all.sarif"

# --- the rule classes (M1: a suite that does not carry a class leaves its plant without a result)
classes="$security/sast-classes.tsv"
expect "every class fired" 0 "unsafe-deserialization	cs/unsafe-deserialization" \
  bash "$gate" classes "$classes" "$samples/planted-all.sarif"
expect "no deserialization result" 1 "the rule class 'unsafe-deserialization' did not fire" \
  bash "$gate" classes "$classes" "$samples/planted-no-deserialization.sarif"
expect "a class that fired on another file" 1 "the rule class 'insecure-crypto' did not fire" \
  bash "$gate" classes "$classes" "$samples/planted-wrong-file.sarif"
expect "no results at all" 1 "did not fire" bash "$gate" classes "$classes" "$samples/scan-none.sarif"
[ "$(wc -l < "$classes" | tr -d ' ')" -ge 4 ] || fail "sast-classes.tsv names fewer than the four required classes"
for class in injection hardcoded-secrets unsafe-deserialization insecure-crypto; do
  grep -q "^$class" "$classes" || fail "sast-classes.tsv has no class $class"
done

# --- the scope floor (M2: a scan that leaves src out of what it reads)
tree="$fixture/tree"
mkdir -p "$tree/src/sub" "$tree/demo" "$tree/src/bin" "$tree/src/obj" "$tree/.dev-data"
touch "$tree/src/A.cs" "$tree/src/sub/B.cs" "$tree/demo/C.cs" "$tree/src/bin/Skipped.cs" "$tree/src/obj/Skipped.cs" \
  "$tree/.dev-data/Cached.cs"
# sarif_of <file>...: a SARIF whose notifications say the scan read those files, and that an extraction error was
# reported for one more (which does not count as a file read)
sarif_of() {
  local file items=""
  for file in "$@"; do
    items+="{\"descriptor\":{\"id\":\"cs/diagnostics/successfully-extracted-files\"},"
    items+="\"locations\":[{\"physicalLocation\":{\"artifactLocation\":{\"uri\":\"$file\"}}}]},"
  done
  items+="{\"descriptor\":{\"id\":\"cs/diagnostics/extraction-errors\"},\"locations\":[{\"physicalLocation\":"
  items+="{\"artifactLocation\":{\"uri\":\"src/ErrorOnly.cs\"}}}]}"
  printf '{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"CodeQL"}},' > "$fixture/read.sarif"
  printf '"invocations":[{"toolExecutionNotifications":[%s]}],' "$items" >> "$fixture/read.sarif"
  printf '"results":[]}]}' >> "$fixture/read.sarif"
}
scope="$security/scope-check.sh"
sarif_of src/A.cs src/sub/B.cs demo/C.cs
expect "every file read" 0 "every first-party .cs file was read by the scan" bash "$scope" "$fixture/read.sarif" "$tree"
expect "the folders and counts" 0 "3 first-party .cs files in the folders: demo src; 3 files read by the scan" \
  bash "$scope" "$fixture/read.sarif" "$tree"
sarif_of src/A.cs demo/C.cs
expect "one file missing" 1 "src/sub/B.cs" bash "$scope" "$fixture/read.sarif" "$tree"
sarif_of
expect "no file read" 1 "lists no file the scan read" bash "$scope" "$fixture/read.sarif" "$tree"
printf '{"runs":' > "$fixture/read.sarif"
expect "a SARIF that is cut" 3 "unreadable" bash "$scope" "$fixture/read.sarif" "$tree"
expect "no SARIF" 3 "no such file" bash "$scope" "$fixture/none.sarif" "$tree"

# --- a SARIF of the size a real scan writes: the gate reads all of it (a reader that quit early would break its pipe)
awk 'BEGIN {
  printf "{\"version\":\"2.1.0\",\"runs\":[{\"tool\":{\"driver\":{\"name\":\"CodeQL\",\"rules\":["
  printf "{\"id\":\"cs/big\",\"defaultConfiguration\":{\"level\":\"warning\"}}]}},\"results\":["
  for (i = 0; i < 30000; i++) {
    printf "%s{\"ruleId\":\"cs/big\",\"message\":{\"text\":\"result %d\"},", (i ? "," : ""), i
    printf "\"locations\":[{\"physicalLocation\":"
    printf "{\"artifactLocation\":{\"uri\":\"src/A.cs\"},\"region\":{\"startLine\":%d}}}]}", i
  }
  printf "]}]}\n"
}' > "$fixture/big.sarif"
expect "a SARIF of many results" 0 "30000 result(s), 0 at the severity floor" bash "$gate" gate "$fixture/big.sarif"

# --- the bundle pin (M4: one changed character of a pin, or of the file)
sast="$repo/docker/test/sast.sh"
abc_sha256='ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad'
printf 'abc' > "$fixture/right.tgz"
printf 'abd' > "$fixture/wrong.tgz"
expect "right file" 0 "match the pins" bash "$sast" verify "$fixture/right.tgz" "$abc_sha256" 3
expect "one character of the hash changed" 3 "SHA256" \
  bash "$sast" verify "$fixture/right.tgz" "${abc_sha256/ba78/ba79}" 3
expect "a file of the same size, other bytes" 3 "SHA256" bash "$sast" verify "$fixture/wrong.tgz" "$abc_sha256" 3
expect "wrong size" 3 "size" bash "$sast" verify "$fixture/right.tgz" "$abc_sha256" 4
expect "no such file" 3 "no such file" bash "$sast" verify "$fixture/none.tgz" "$abc_sha256" 3
expect "no subcommand" 2 "usage" bash "$sast"
cache="$fixture/cache"
expect "fetch of a wrong file" 3 "refused" env SAST_BUNDLE_URL="file://$fixture/wrong.tgz" bash "$sast" fetch "$cache"
[ -z "$(ls -A "$cache")" ] || fail "fetch of a wrong file left files behind: $(ls -A "$cache")"
expect "install with no download" 3 "no such file" bash "$sast" install "$cache"

# --- the planted scan and the real scan, against a fake CodeQL that answers like the real one
work="$fixture/work"
mkdir -p "$work/docker/test" "$work/src/bin" "$work/demo" "$work/tests" "$work/.dev-data" "$work/artifacts"
cp "$sast" "$work/docker/test/sast.sh"
cp -R "$security" "$work/docker/test/security"
touch "$work/src/A.cs" "$work/demo/B.cs" "$work/tests/C.cs" "$work/src/bin/Built.cs" "$work/.dev-data/Cached.cs"
wsast="$work/docker/test/sast.sh"
bundle="$fixture/bundle"
mkdir -p "$bundle/bundle/codeql"
cat > "$bundle/bundle/codeql/codeql" << 'FAKE'
#!/usr/bin/env bash
# A CodeQL that records its calls and answers from canned files: FAKE_SARIF is the SARIF of the planted scan and
# FAKE_SCAN_SARIF the SARIF of the real one. Like the real one it lists in the SARIF, as files it read, the .cs files
# of the source root the database was created from.
echo "$*" >> "$FAKE_CALLS"
[ "$1" = version ] && { echo 2.27.6; exit 0; }
if [ "$2" = create ]; then
  mkdir -p "$3"
  root=""
  for arg in "$@"; do case "$arg" in --source-root=*) root="${arg#--source-root=}" ;; esac; done
  (cd "$root" && find . -name '*.cs' | sed 's#^\./##') > "$3/fake-files.txt"
fi
if [ "$2" = analyze ]; then
  out=""
  for arg in "$@"; do case "$arg" in --output=*) out="${arg#--output=}" ;; esac; done
  case "$3" in *planted-db) src="$FAKE_SARIF" ;; *) src="$FAKE_SCAN_SARIF" ;; esac
  if [ "$src" = EMPTY ]; then
    : > "$out"
  else
    items="$(while read -r f; do
      printf '{"descriptor":{"id":"cs/diagnostics/successfully-extracted-files"},'
      printf '"locations":[{"physicalLocation":{"artifactLocation":{"uri":"%s"}}}]},' "$f"
    done < "$3/fake-files.txt")"
    sed "s#\"@NOTIFICATIONS@\"#[${items%,}]#" "$src" > "$out"
  fi
fi
FAKE
chmod +x "$bundle/bundle/codeql/codeql"
export FAKE_CALLS="$fixture/calls"
results="$fixture/results"
mkdir -p "$results"
export FAKE_SARIF="$samples/planted-all.sarif" FAKE_SCAN_SARIF="$samples/scan-clean.sarif"

expect "scan before the planted scan" 3 "the planted scan did not run" bash "$wsast" scan "$bundle" "$results"
rm -f "$FAKE_CALLS"
expect "planted scan, every class fires" 0 "insecure-crypto	cs/weak-encryption" \
  bash "$wsast" planted "$bundle" "$results"
for file in Planted.csproj PlantedInjection.cs PlantedSecret.cs PlantedDeserialization.cs PlantedCrypto.cs; do
  [ -s "$results/planted/$file" ] || fail "the plant lacks $file"
done
FAKE_SARIF="$samples/planted-no-deserialization.sarif" expect "planted scan, a class does not fire" 1 \
  "the rule class 'unsafe-deserialization' did not fire" bash "$wsast" planted "$bundle" "$fixture/results-red"
FAKE_SARIF=EMPTY expect "planted scan, no SARIF written" 3 "wrote no SARIF" \
  bash "$wsast" planted "$bundle" "$fixture/results-empty"
expect "real scan, no result at the floor" 0 "0 at the severity floor" bash "$wsast" scan "$bundle" "$results"
expect "the scope names every first-party file" 0 "3 first-party .cs files" cat "$results/scope.txt"
if grep -q 'Built.cs\|Cached.cs' "$results/scope.txt" "$results/sast.sarif"; then
  fail "the scan copy holds build output or a cache"
fi
evidence="$results/sast-evidence.txt"
for text in "tool: CodeQL CLI" "sarif: tool	CodeQL" "sarif: version	2.27.6" \
  "docker/test/security/csharp-sast.qls" \
  "cs/hardcoded-credentials" "folders: demo src tests" "exclusions: .git .dev-data .dev-temp artifacts bin obj" \
  "severity mapping" \
  "insecure-crypto	cs/weak-encryption" "3 first-party .cs files"; do
  grep -qF -- "$text" "$evidence" || fail "sast-evidence.txt lacks '$text': $(cat "$evidence")"
done
FAKE_SCAN_SARIF="$samples/scan-error-by-rule.sarif" expect "real scan, a result at the floor" 1 "severity floor" \
  bash "$wsast" scan "$bundle" "$results"
[ -s "$results/sast-evidence.txt" ] || fail "no evidence file after a scan that failed the gate"
FAKE_SCAN_SARIF=EMPTY expect "real scan, no SARIF written" 3 "wrote no SARIF" bash "$wsast" scan "$bundle" "$results"
# one suite and one set of flags for both scans: the analyze calls differ only in the database and the output
awk '$1 == "database" && $2 == "analyze" {
  gsub(/[^ ]*-db/, "DB"); gsub(/--output=[^ ]*/, "OUT"); print
}' "$FAKE_CALLS" | sort -u > "$fixture/analyze-calls"
[ "$(wc -l < "$fixture/analyze-calls" | tr -d ' ')" = 1 ] \
  || fail "the two scans analyze differently: $(cat "$fixture/analyze-calls")"
grep -q 'security/csharp-sast.qls --format=sarif-latest' "$fixture/analyze-calls" \
  || fail "the suite is not the repository's: $(cat "$fixture/analyze-calls")"
# the suite is the shipped security-extended suite, imported whole, and only adds queries
grep -q '^- import: codeql-suites/csharp-security-extended.qls$' "$security/csharp-sast.qls" \
  || fail "csharp-sast.qls does not import security-extended"
if grep -qE '^- (exclude|include)|^  (exclude|include)' "$security/csharp-sast.qls"; then
  fail "csharp-sast.qls selects or excludes queries"
fi
for query in CWE-798/HardcodedCredentials CWE-798/HardcodedConnectionString CWE-321/HardcodedEncryptionKey; do
  grep -q "^- query: Security Features/$query.ql\$" "$security/csharp-sast.qls" || fail "csharp-sast.qls lacks $query"
done
awk '$1 == "database" && $2 == "create" { gsub(/--source-root=[^ ]*/, "ROOT"); gsub(/ [^ ]*-db /, " DB "); print }' \
  "$FAKE_CALLS" | sort -u > "$fixture/create-calls"
[ "$(wc -l < "$fixture/create-calls" | tr -d ' ')" = 1 ] \
  || fail "the two scans create differently: $(cat "$fixture/create-calls")"
grep -q -- '--build-mode=none' "$fixture/create-calls" || fail "the build mode is not none"
# the exclusion list of the scan copy and the one of the scope check are two lists that must stay the same
copy_list="$(sed -n 's/^readonly excluded_names=(\(.*\))$/\1/p' "$sast")"
check_list="$(sed -n 's/^readonly not_source=(\(.*\))$/\1/p' "$security/scope-check.sh")"
[ -n "$copy_list" ] && [ "$copy_list" = "$check_list" ] \
  || fail "the exclusion lists differ: '$copy_list' and '$check_list'"
# the scan copy: a database made without src fails the scope floor (M2)
sed -i 's/^readonly excluded_names=(\(.*\))/readonly excluded_names=(\1 src)/' "$wsast"
expect "a scan copy that leaves src out" 1 "FAILED" bash "$wsast" scan "$bundle" "$results"
cp "$sast" "$wsast"

# --- stage.sh runs the steps in order and stops at the first that fails
stagedir="$fixture/stage"
mkdir -p "$stagedir/docker/test"
cp "$repo/docker/test/stage.sh" "$repo/docker/test/output-dirs.sh" "$stagedir/docker/test/"
cat > "$stagedir/docker/test/sast.sh" << 'FAKE'
#!/usr/bin/env bash
echo "sast.sh $1" >> "$STAGE_CALLS"
[ "$1" != "${STAGE_FAIL:-none}" ] || exit 7
FAKE
export STAGE_CALLS="$fixture/stage-calls"
bash "$stagedir/docker/test/stage.sh" prepare sast > /dev/null 2>&1 || fail "prepare sast failed"
[ -d "$stagedir/.dev-data/codeql" ] || fail "prepare did not make the CodeQL cache folder"
: > "$STAGE_CALLS"
expect "stage sast" 0 "sast: PASS" bash "$stagedir/docker/test/stage.sh" run sast
[ "$(cat "$STAGE_CALLS")" = "$(printf 'sast.sh fetch\nsast.sh install\nsast.sh planted\nsast.sh scan')" ] \
  || fail "stage sast ran: $(cat "$STAGE_CALLS")"
for failing in fetch install planted; do
  : > "$STAGE_CALLS"
  STAGE_FAIL="$failing" expect "stage sast, $failing fails" 7 "sast-$failing: FAILED" \
    bash "$stagedir/docker/test/stage.sh" run sast
  grep -q 'sast.sh scan' "$STAGE_CALLS" && fail "the scan ran after $failing failed"
done
expect "sdk of the stage" 0 "" bash "$stagedir/docker/test/stage.sh" sdk sast

# --- run.sh runs the stage as image build, prepare, sdk, run
# shellcheck source=tests/shell/lib/apil21-fake-docker.bash
source "$repo/tests/shell/lib/apil21-fake-docker.bash"
make_repo "$fixture" runrepo
status=0
run_sh "$made_repo" unset sast || status=$?
[ "$status" -eq 0 ] || fail "run.sh sast exited $status: $(tail -n 3 "$fixture/run.log")"
got="$(awk -F '\t' '$1 == "compose" {print $3}' "$APIL21_RECORD")"
stage_call() { printf 'run --rm tests bash docker/test/stage.sh %s' "$1"; }
want="$(printf 'build --quiet tests\n%s\n%s\n%s' "$(stage_call 'prepare sast')" "$(stage_call 'sdk sast')" \
  "$(stage_call 'run sast')")"
[ "$got" = "$want" ] || fail "run.sh sast called: $got"
status=0
run_sh "$made_repo" unset sast-nope || status=$?
[ "$status" -eq 2 ] || fail "run.sh accepted an unknown stage ($status)"

[ "$failures" -eq 0 ]
echo "PASS apil189-sast-gates: the SAST gates refuse what they must, pass what they must, and the stage runs in order"
