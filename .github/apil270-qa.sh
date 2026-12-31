#!/usr/bin/env bash
# QA APIL-270, throwaway branch only. Never merged. Third run: the source parity matrix alone, output unfiltered.
set -uo pipefail
project=tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj
mkdir -p .dev-temp/home .dev-temp/qa
sdk() {
    docker run --rm --user "$(id -u):$(id -g)" -e HOME=/src/.dev-temp/home \
        -v "$PWD:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 "$@"
}
sdk dotnet build "$project" -c Release >.dev-temp/qa/build.log 2>&1 || { tail -40 .dev-temp/qa/build.log; exit 1; }
sdk dotnet test "$project" -c Release --no-build --logger "console;verbosity=normal" \
    --filter "FullyQualifiedName~QaSourceParity" >.dev-temp/qa/parity.log 2>&1
rc=$?
grep -v 'QA-PARITY left out' .dev-temp/qa/parity.log | cut -c1-600 | tail -90
grep -c 'QA-PARITY left out' .dev-temp/qa/parity.log
echo "QA-RESULT parity exit=$rc"
exit $rc
