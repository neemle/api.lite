#!/usr/bin/env bash
# QA APIL-270, throwaway branch only. Never merged.
set -uo pipefail
base=5aec65066d8e7b615ac8919a587b812c6fb3effc
project=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
mkdir -p .dev-temp/home .dev-temp/qa
verdict=0

sdk() {
    docker run --rm --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home -e QA_DUMP_DIR="${DUMP:-}" \
        -v "$PWD:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 "$@"
}
build() { sdk dotnet build "$project" -c Release >.dev-temp/qa/build.log 2>&1 || { tail -40 .dev-temp/qa/build.log; return 1; }; }
run_tests() { sdk dotnet test "$project" -c Release --no-build --logger "console;verbosity=normal" --filter "$1"; }

echo "=== 1 head: dump and parity"
build || exit 1
DUMP=/src/.dev-temp/qa/head run_tests "FullyQualifiedName~QaOutputDump" >.dev-temp/qa/dump-head.log 2>&1 \
    || { cat .dev-temp/qa/dump-head.log; exit 1; }
run_tests "FullyQualifiedName~QaSourceParity" >.dev-temp/qa/parity.log 2>&1
rc=$?
grep -E 'QA-PARITY|Total tests|Passed:|Failed:|rest=\[|error' .dev-temp/qa/parity.log | head -80
echo "QA-RESULT parity exit=$rc"
[ $rc -eq 0 ] || verdict=1

echo "=== 2 base: dump"
git checkout -q "$base" -- src/Neemle.ApiLite.Generator
rm src/Neemle.ApiLite.Generator/ArgumentSource.cs
rm tests/Neemle.ApiLite.UnitTests/QaApil270/QaSourceParityTests.cs
rm -r tests/Neemle.ApiLite.UnitTests/RestArgumentSource
git diff --stat "$base" -- src
[ -z "$(git diff "$base" -- src)" ] && echo "QA-RESULT base src equals base" || { echo "QA-RESULT base src differs"; exit 1; }
build || exit 1
DUMP=/src/.dev-temp/qa/base run_tests "FullyQualifiedName~QaOutputDump" >.dev-temp/qa/dump-base.log 2>&1 \
    || { cat .dev-temp/qa/dump-base.log; exit 1; }

echo "=== 3 compare base and head"
for d in .dev-temp/qa/head/*/; do
    n=$(basename "$d")
    echo "QA-DUMP $n files=$(ls "$d" | wc -l) bytes=$(cat "$d"*.cs | wc -c)" \
        "maps=$(cat "$d"ApiLite.Endpoints.g.cs 2>/dev/null | grep -oE 'app\.Map[A-Za-z]+\(' | wc -l)" \
        "input-errors=$(wc -l <"$d"_input-errors.txt) output-errors=$(wc -l <"$d"_output-errors.txt)" \
        "diagnostics=$(wc -l <"$d"_generator-diagnostics.txt)"
    head -5 "$d"_input-errors.txt "$d"_output-errors.txt
    cut -d' ' -f1,2 "$d"_generator-diagnostics.txt | sort | uniq -c
done
if diff -r .dev-temp/qa/base .dev-temp/qa/head; then
    echo "QA-RESULT base-vs-head IDENTICAL"
else
    echo "QA-RESULT base-vs-head DIFFERENT"; verdict=1
fi

echo "=== 4 control and QA mutants on head"
git checkout -q HEAD -- src tests
git status --short -- src tests
mutate() { # name file old new
    python3 -I - "$2" "$3" "$4" <<'EOF'
import sys
path, old, new = sys.argv[1:]
text = open(path, encoding="utf-8").read()
if text.count(old) != 1:
    raise SystemExit(f"{path}: expected one {old!r}, found {text.count(old)}")
open(path, "w", encoding="utf-8").write(text.replace(old, new))
EOF
}
emit=src/Neemle.ApiLite.Generator/EndpointEmit.cs
bind=src/Neemle.ApiLite.Generator/ArgumentSource.cs

# Control: the comparison must see a one-name change of the emitted query code.
mutate control $emit 'var held = "__q_" + name;' 'var held = "__qz_" + name;' || exit 1
build || exit 1
DUMP=/src/.dev-temp/qa/control run_tests "FullyQualifiedName~QaOutputDump" >.dev-temp/qa/dump-control.log 2>&1 || verdict=1
if diff -rq .dev-temp/qa/head .dev-temp/qa/control >/dev/null; then
    echo "QA-RESULT control NOT SEEN"; verdict=1
else
    echo "QA-RESULT control seen: $(diff -rq .dev-temp/qa/head .dev-temp/qa/control | wc -l) files differ"
fi
git checkout -q HEAD -- src

mutant() { # name file old new
    mutate "$@" || { verdict=1; return; }
    if build; then
        run_tests "FullyQualifiedName~RestArgumentSource" >.dev-temp/qa/mutant.log 2>&1
        rc=$?
        echo "QA-MUTANT $1 exit=$rc $(grep -E 'Total tests|  Passed: |  Failed: ' .dev-temp/qa/mutant.log | tr -s ' \n' ' ')"
    else
        echo "QA-MUTANT $1 did not build"; verdict=1
    fi
    git checkout -q HEAD -- src
}
mutant query-bypasses-source $bind \
    'EndpointEmit.Query(p.Name, p.QueryType!, p.QueryRequired, source)' \
    'EndpointEmit.Query(p.Name, p.QueryType!, p.QueryRequired, EndpointEmit.Rest)'
mutant user-text-bypasses-source $bind 'CurrentUserEmit.Id : source.User)' 'CurrentUserEmit.Id : Cs.Id("__uid"))'
mutant pat-bypasses-source $bind 'p.Name, source.Pat)' 'p.Name, EndpointEmit.Rest.Pat)'
mutant gate-held-bypasses-source $bind 'source.Gated(plan))]' 'EndpointEmit.HookId(plan))]'
mutant rules-bypass-sink $emit '.Select(c => Refuse(c.Condition, c.Message, source))' \
    '.Select(c => Refuse(c.Condition, c.Message, Rest))'

echo "QA-RESULT verdict=$verdict"
exit $verdict
