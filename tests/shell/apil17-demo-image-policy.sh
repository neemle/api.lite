#!/usr/bin/env bash
# Provenance: APIL-17, reworked by APIL-202 for the static NativeAOT image. The policy of the production demo image
# (§601.4, docs/demo-image.md), read from the files: docker/demo/Dockerfile, the root .dockerignore, docker-compose.yml
# and .env. usage: apil17-demo-image-policy.sh [repo]
# Run without a repository argument, the script also checks itself: every row of mutants() is a copy of the files with
# one change, and the policy must refuse it for the reason the row names (APIL-202).
set -uo pipefail

repo="${1:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)}"
dockerfile="$repo/docker/demo/Dockerfile"
testfile="$repo/docker/test/Dockerfile"
ignore="$repo/.dockerignore"
compose="$repo/docker-compose.yml"
env_file="$repo/.env"
failures=0

fail() {
  printf 'FAIL: %s\n' "$*" >&2
  failures=$((failures + 1))
}

for file in "$dockerfile" "$testfile" "$ignore" "$compose" "$env_file"; do
  [ -f "$file" ] || { fail "missing file: ${file#"$repo"/}"; }
done
[ "$failures" -eq 0 ] || exit 1

# The instructions of the Dockerfile with comments and blank lines removed; continuation lines are joined.
instructions() {
  sed -e 's/^[[:space:]]*#.*$//' "$1" | sed -e ':a' -e '/\\$/N; s/\\\n[[:space:]]*/ /; ta' | grep -v '^[[:space:]]*$'
}
all="$(instructions "$dockerfile")"
froms="$(grep -E '^FROM ' <<<"$all")"
final="$(awk '/^FROM /{n=0} {a[n++]=$0} END{for(i=0;i<n;i++)print a[i]}' <<<"$all")"
build="$(awk '/^FROM /{n++} n==1' <<<"$all")"

[ "$(grep -c . <<<"$froms")" -ge 2 ] || fail "the Dockerfile is not multi-stage (two FROM lines at least)"

# The final stage is the empty image: FROM scratch (an optional stage name), the one word that is not a pulled image
# and so has no tag. Nothing else is exempt: every other FROM, in either Dockerfile, is named by its major version only
# (10.0, 10.0-alpine), with no patch number, no digest, no latest and a tag.
final_from="$(head -n1 <<<"$final")"
[[ "$final_from" =~ ^FROM\ scratch(\ AS\ [a-z]+)?$ ]] \
  || fail "the final stage is not FROM scratch: $final_from"
checked_froms="$froms"
if [[ "$final_from" =~ ^FROM\ scratch(\ AS\ [a-z]+)?$ ]]; then
  checked_froms="$(sed '$d' <<<"$froms")"
fi
test_froms="$(instructions "$testfile" | grep -E '^FROM ')"
while read -r _ image _; do
  if ! [[ "$image" =~ ^[a-z0-9./_-]+:[0-9]+(\.[0-9]+)?(-[a-z]+)*$ ]]; then
    fail "FROM $image: not a major-version tag (no patch number, no digest, no latest)"
  fi
done <<<"$checked_froms
$test_froms"
grep -qE ':latest|^FROM [^:@ ]+( |$)' <<<"$checked_froms" && fail "a FROM line names latest or no tag"

# The build stage is the Alpine (musl) SDK of the major the test image uses: the demo is published as a static musl
# executable, which needs the musl toolchain, so the tag is the test image's tag plus -alpine.
sdk_tag() { grep -E '^FROM mcr.microsoft.com/dotnet/sdk:' <<<"$1" | head -n1 | grep -oE 'sdk:[^ ]+'; }
[ -n "$(sdk_tag "$all")" ] || fail "the build stage does not name the SDK image"
[ "$(sdk_tag "$all")" = "$(sdk_tag "$(instructions "$testfile")")-alpine" ] \
  || fail "the SDK of the demo image is not the tag of docker/test/Dockerfile plus -alpine: $(sdk_tag "$all")"

# The build publishes a fully static NativeAOT executable for musl and fails when the result is not static.
grep -qE '^RUN .*dotnet publish ' <<<"$build" || fail "the build stage does not run dotnet publish"
grep -qF -- '-p:PublishAot=true' <<<"$build" || fail "the build stage does not publish with -p:PublishAot=true"
grep -qF -- 'PublishAot=false' <<<"$build" && fail "the build stage publishes with PublishAot=false"
grep -qF -- '-p:StaticExecutable=true' <<<"$build" || fail "the build stage does not publish with -p:StaticExecutable=true"
grep -qF -- '-p:InvariantGlobalization=true' <<<"$build" \
  || fail "the build stage does not publish with -p:InvariantGlobalization=true"
# A static musl executable cannot load libssl at run time: OpenSSL is linked in, or the demo ends at its first hash
# (APIL-227; tests/AotOpenSslProbe runs the image).
# The property is read on the publish itself: on the pack, or on any other command of the stage, it links nothing.
publish="$(grep -oE 'dotnet publish [^&;|]*' <<<"$build")"
grep -qE -- '(^|[[:space:]])-p:StaticOpenSslLinking=true([[:space:]]|$)' <<<"$publish" \
  || fail "the build stage does not publish with -p:StaticOpenSslLinking=true"
for package in cmake openssl-dev openssl-libs-static; do
  grep -qE "^RUN apk add ([^&;|]* )?$package( |\$)" <<<"$build" \
    || fail "the build stage does not add $package, which -p:StaticOpenSslLinking=true needs"
done
# The demo has a Directory.Build.props of its own that does not import the repository's (the demo guard keeps the demo
# apart), so the repository's TreatWarningsAsErrors does not reach it: the publish itself asks for it and fails on a
# trim or AOT warning, except the NuGet audit warnings the repository's file also exempts. A warning of the native
# compile does not fail the publish, so a green build is no proof of zero warnings: CI reads the publish output
# (tests/AotValidationProbe/warnings.sh, APIL-228).
grep -qF -- '-p:TreatWarningsAsErrors=true' <<<"$build" \
  || fail "the build stage does not publish with -p:TreatWarningsAsErrors=true (a publish warning must fail the build)"
for code in NU1901 NU1902 NU1903 NU1904; do
  grep -qE -- "-p:WarningsNotAsErrors=[^ ]*$code" <<<"$build" \
    || fail "the build stage does not exempt $code (-p:WarningsNotAsErrors) from TreatWarningsAsErrors"
done
grep -qE 'rid=linux-musl-x64' <<<"$build" && grep -qE 'rid=linux-musl-arm64' <<<"$build" \
  && grep -qF -- '-r "$rid"' <<<"$build" \
  || fail "the build stage does not publish for linux-musl-x64 (linux-musl-arm64 on an arm64 builder) with -r \"\$rid\""
grep -qE '^RUN .*readelf .*INTERP' <<<"$build" && grep -qE '^RUN .*readelf .*NEEDED' <<<"$build" \
  || fail "the build stage has no static-executable check (readelf for INTERP and NEEDED)"

# The final stage holds one file and nothing else is run in it: no RUN, one COPY of the published executable only.
grep -qE '^(RUN|ADD) ' <<<"$final" && fail "the final stage has a RUN or ADD instruction"
[ "$(grep -cE '^COPY ' <<<"$final")" -eq 1 ] && grep -qE '^COPY --from=build /out/ApiLiteDemo (\./ApiLiteDemo|/app/ApiLiteDemo)$' <<<"$final" \
  || fail "the final stage is not exactly one 'COPY --from=build /out/ApiLiteDemo ...' (the single executable)"
grep -qxF 'WORKDIR /app' <<<"$final" || fail "the final stage does not set WORKDIR /app"

# Non-root, by number: a scratch image has no passwd file, so a name or the chiseled APP_UID variable cannot resolve.
user_line="$(grep -E '^USER ' <<<"$final" | tail -n1)"
[[ "$user_line" =~ ^USER\ [1-9][0-9]*(:[1-9][0-9]*)?$ ]] \
  || fail "the final stage does not run as a non-root numeric user (USER line: '${user_line:-none}')"

# No shell and no curl: the HEALTHCHECK and the ENTRYPOINT name the binary, in exec form, exactly (a wrong name must
# not pass; docker/test/prod-target.sh runs the declared command and requires this one).
health="$(grep -E '^HEALTHCHECK ' <<<"$final")"
[[ "$health" =~ \ CMD\ \[\"\./ApiLiteDemo\",\ \"--health\"\]$ ]] \
  || fail "the HEALTHCHECK is not exactly CMD [\"./ApiLiteDemo\", \"--health\"] (exec form)"
grep -qE '\b(curl|wget)\b' <<<"$final" && fail "the final stage uses curl or wget, which a scratch image does not have"
grep -qxF 'ENTRYPOINT ["./ApiLiteDemo"]' <<<"$final" || fail "the final stage has no exec-form ENTRYPOINT [\"./ApiLiteDemo\"]"

for entry in '*' '**/bin/' '**/obj/'; do
  grep -qxF -- "$entry" "$ignore" || fail ".dockerignore lacks the line '$entry'"
done
for leak in '!.git' '!.env' '!.dev-data' '!.dev-temp' '!tests' '!artifacts'; do
  grep -qE "^${leak}(/|\$)" "$ignore" && fail ".dockerignore lets '$leak' into the build context"
done

grep -qE '^\s+dockerfile: docker/demo/Dockerfile$' "$compose" || fail "compose does not build docker/demo/Dockerfile"
grep -qF -- '"${APILITE_DEMO_BIND:-127.0.0.1}:${APILITE_DEMO_PORT:-5088}:8080"' "$compose" \
  || fail "compose does not publish 8080 on \${APILITE_DEMO_BIND:-127.0.0.1}:\${APILITE_DEMO_PORT:-5088}"
grep -qE '^\s+read_only: true$' "$compose" || fail "compose does not set read_only: true"
grep -qE '^\s+- ALL$' "$compose" || fail "compose does not drop every capability"
grep -qF -- 'no-new-privileges:true' "$compose" || fail "compose lacks no-new-privileges"
grep -qE '^\s+privileged:|network_mode: *host' "$compose" && fail "compose asks for privileges or the host network"

port="$(sed -n 's/^APILITE_DEMO_PORT=\(.*\)$/\1/p' "$env_file")"
[[ "$port" =~ ^[0-9]+$ ]] && [ "$port" -ge 1024 ] && [ "$port" -le 65535 ] \
  || fail ".env: APILITE_DEMO_PORT is not a port from 1024 to 65535: '$port'"
bind="$(sed -n 's/^APILITE_DEMO_BIND=\(.*\)$/\1/p' "$env_file")"
[ "$bind" = "127.0.0.1" ] || fail ".env: APILITE_DEMO_BIND is not the loopback 127.0.0.1"
grep -qiE '^[A-Z_]*(PASSWORD|SECRET|TOKEN|KEY)[A-Z_]*=' "$env_file" && fail ".env holds a secret-looking variable"

[ "$failures" -eq 0 ] || exit 1

# The mutants (only when the script runs on its own repository): a copy of the files with one change each, which this
# policy must refuse, and refuse for the reason named. A mutant the policy lets through, or refuses for another reason,
# is a hole in the policy.
if [ "$#" -eq 0 ]; then
  work="$(mktemp -d)"
  trap 'rm -rf "$work"' EXIT
  refused=0
  # mutant <label> <demo|test> <expected message fragment> <sed args...>
  mutant() {
    local label="$1" which="$2" expect="$3" out status=0
    shift 3
    rm -rf "$work/copy"
    mkdir -p "$work/copy/docker/demo" "$work/copy/docker/test"
    cp "$dockerfile" "$work/copy/docker/demo/Dockerfile"
    cp "$testfile" "$work/copy/docker/test/Dockerfile"
    cp "$ignore" "$work/copy/.dockerignore"
    cp "$compose" "$work/copy/docker-compose.yml"
    cp "$env_file" "$work/copy/.env"
    case "$which" in
      demo) sed -i "$@" "$work/copy/docker/demo/Dockerfile" ;;
      test) sed -i "$@" "$work/copy/docker/test/Dockerfile" ;;
    esac
    if cmp -s "$dockerfile" "$work/copy/docker/demo/Dockerfile" && cmp -s "$testfile" "$work/copy/docker/test/Dockerfile"; then
      fail "mutant '$label' changed nothing"
      return
    fi
    out="$(bash "${BASH_SOURCE[0]}" "$work/copy" 2>&1)" || status=$?
    if [ "$status" -eq 0 ]; then
      fail "mutant '$label' was not refused"
    elif ! grep -qF -- "$expect" <<<"$out"; then
      fail "mutant '$label' was refused, but not for '$expect':
$out"
    else
      refused=$((refused + 1))
    fi
  }
  # The green row: the unchanged copy passes.
  rm -rf "$work/copy"
  mkdir -p "$work/copy/docker/demo" "$work/copy/docker/test"
  cp "$dockerfile" "$work/copy/docker/demo/Dockerfile"
  cp "$testfile" "$work/copy/docker/test/Dockerfile"
  cp "$ignore" "$work/copy/.dockerignore"
  cp "$compose" "$work/copy/docker-compose.yml"
  cp "$env_file" "$work/copy/.env"
  bash "${BASH_SOURCE[0]}" "$work/copy" > /dev/null 2>&1 || fail "the unchanged copy of the files is refused"

  mutant 'final stage is the chiseled image' demo 'not FROM scratch' \
    's|^FROM scratch AS final|FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final|'
  mutant 'final stage is ubuntu:24.04' demo 'not FROM scratch' 's|^FROM scratch AS final|FROM ubuntu:24.04 AS final|'
  mutant 'final stage is ubuntu with no tag' demo 'names latest or no tag' 's|^FROM scratch AS final|FROM ubuntu AS final|'
  mutant 'a middle stage is scratch' demo 'not a major-version tag' 's|^FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build|FROM scratch AS build|'
  mutant 'final stage has a RUN' demo 'has a RUN or ADD' '/^WORKDIR \/app$/a RUN true'
  mutant 'final stage has an ADD' demo 'has a RUN or ADD' '/^WORKDIR \/app$/a ADD x /x'
  mutant 'final stage copies the whole folder' demo 'exactly one' 's|^COPY --from=build /out/ApiLiteDemo .*|COPY --from=build /out/ .|'
  mutant 'final stage copies a second file' demo 'exactly one' '/^COPY --from=build /a COPY --from=build /out/ApiLiteDemo.dbg ./'
  mutant 'final stage copies another file' demo 'exactly one' 's|^COPY --from=build /out/ApiLiteDemo .*|COPY --from=build /out/ApiLiteDemo.dbg ./|'
  mutant 'no WORKDIR /app' demo 'WORKDIR /app' '/^WORKDIR \/app$/d'
  mutant 'PublishAot=false' demo 'PublishAot=false' 's/PublishAot=true/PublishAot=false/'
  mutant 'no PublishAot' demo '-p:PublishAot=true' 's/ -p:PublishAot=true//'
  mutant 'no StaticExecutable' demo 'StaticExecutable=true' 's/ -p:StaticExecutable=true//'
  mutant 'StaticExecutable=false' demo 'StaticExecutable=true' 's/StaticExecutable=true/StaticExecutable=false/'
  mutant 'no TreatWarningsAsErrors' demo 'TreatWarningsAsErrors=true' 's/ -p:TreatWarningsAsErrors=true//'
  mutant 'TreatWarningsAsErrors=false' demo 'TreatWarningsAsErrors=true' 's/TreatWarningsAsErrors=true/TreatWarningsAsErrors=false/'
  mutant 'no WarningsNotAsErrors' demo 'does not exempt NU1901' 's/ -p:WarningsNotAsErrors=[^ ]*//'
  mutant 'NU1903 not exempt' demo 'does not exempt NU1903' 's/NU1903%3B//'
  mutant 'no InvariantGlobalization' demo 'InvariantGlobalization=true' 's/ -p:InvariantGlobalization=true//'
  mutant 'no StaticOpenSslLinking' demo 'StaticOpenSslLinking=true' 's/ -p:StaticOpenSslLinking=true//'
  mutant 'StaticOpenSslLinking=false' demo 'StaticOpenSslLinking=true' 's/StaticOpenSslLinking=true/StaticOpenSslLinking=false/'
  mutant 'StaticOpenSslLinking on the pack alone' demo 'StaticOpenSslLinking=true' \
    -e 's/ -p:StaticOpenSslLinking=true//g' -e '/^RUN dotnet pack /s/ -m:1/ -p:StaticOpenSslLinking=true -m:1/'
  mutant 'StaticOpenSslLinking inside another property' demo 'StaticOpenSslLinking=true' \
    's/ -p:StaticOpenSslLinking=true/ -p:BuildNotes=-p:StaticOpenSslLinking=true/'
  mutant 'no cmake' demo 'does not add cmake' '/^RUN apk/s/ cmake//'
  mutant 'no openssl headers' demo 'does not add openssl-dev' '/^RUN apk/s/ openssl-dev//'
  mutant 'no static openssl libraries' demo 'does not add openssl-libs-static' '/^RUN apk/s/ openssl-libs-static//'
  mutant 'no musl x64 runtime identifier' demo 'linux-musl-x64' 's/rid=linux-musl-x64/rid=linux-x64/'
  mutant 'no musl arm64 runtime identifier' demo 'linux-musl-x64' 's/rid=linux-musl-arm64/rid=linux-arm64/'
  mutant 'publish ignores the runtime identifier' demo 'linux-musl-x64' 's/-r "\$rid"/-r linux-x64/'
  mutant 'no staticness check (INTERP)' demo 'no static-executable check' 's/INTERP/XXXXXX/g'
  mutant 'no staticness check (NEEDED)' demo 'no static-executable check' 's/NEEDED/XXXXXX/g'
  mutant 'no staticness check (readelf)' demo 'no static-executable check' 's/readelf/true/g'
  mutant 'SDK tag is not alpine' demo 'plus -alpine' 's|sdk:10.0-alpine|sdk:10.0|'
  mutant 'SDK tag has a patch number' demo 'plus -alpine' 's|sdk:10.0-alpine|sdk:10.0.5-alpine|'
  mutant 'SDK major differs from the test image' demo 'plus -alpine' 's|sdk:10.0-alpine|sdk:9.0-alpine|'
  mutant 'SDK tag is latest' demo 'names latest or no tag' 's|sdk:10.0-alpine|sdk:latest|'
  mutant 'the test image moves to another major' test 'plus -alpine' 's|sdk:10.0|sdk:11.0|'
  mutant 'HEALTHCHECK names another binary' demo 'HEALTHCHECK is not exactly' 's|CMD \["./ApiLiteDemo", "--health"\]|CMD ["./Wrong", "--health"]|'
  mutant 'HEALTHCHECK in shell form' demo 'HEALTHCHECK is not exactly' 's|CMD \["./ApiLiteDemo", "--health"\]|CMD ./ApiLiteDemo --health|'
  mutant 'HEALTHCHECK has another argument' demo 'HEALTHCHECK is not exactly' 's|"--health"\]|"--health", "--x"]|'
  mutant 'HEALTHCHECK uses curl' demo 'curl or wget' 's|CMD \["./ApiLiteDemo", "--health"\]|CMD ["curl", "-f", "http://127.0.0.1:8080/"]|'
  mutant 'ENTRYPOINT changed' demo 'ENTRYPOINT' 's|^ENTRYPOINT \["./ApiLiteDemo"\]|ENTRYPOINT ["./Other"]|'
  mutant 'ENTRYPOINT in shell form' demo 'ENTRYPOINT' 's|^ENTRYPOINT \["./ApiLiteDemo"\]|ENTRYPOINT ./ApiLiteDemo|'
  mutant 'USER root' demo 'non-root' 's|^USER 1654|USER root|'
  mutant 'USER 0' demo 'non-root' 's|^USER 1654|USER 0|'
  mutant 'USER from APP_UID' demo 'non-root' 's|^USER 1654|USER $APP_UID|'
  mutant 'no USER' demo 'non-root' '/^USER /d'
  [ "$failures" -eq 0 ] || exit 1
  mutants_note=", $refused mutants refused"
fi

echo "PASS apil17-demo-image-policy: major-only images, static scratch final stage, non-root, exec HEALTHCHECK, ignore, compose${mutants_note:-}"
