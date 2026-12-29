# The production image of the demo (docs/demo-image.md). Build from the repository root:
#   docker build -f docker/demo/Dockerfile -t apilite-demo:local .
# or run the root docker-compose.yml. Two stages: the Alpine SDK packs the library and publishes the demo as a fully
# static NativeAOT executable for musl, and the final stage is `FROM scratch` holding that one file: no shell, no
# package manager, no libc, no shared library, no curl. §601.4 prefers a distroless final stage; the empty image is the
# strictest one there is.
#
# The SDK is the one docker/test/Dockerfile names, in its Alpine variant: the musl toolchain NativeAOT needs for a
# static executable is on Alpine (tests/shell/apil17-demo-image-policy.sh checks that the demo's tag is the test
# image's tag plus -alpine). Both images are named by the major version only (the project never pins an exact
# version): the tag floats within 10.0, so a rebuild takes the latest patch of the SDK. The packages added with apk
# float the same way. Floating major tags without a digest, and unpinned packages, are the owner's decision, a
# deviation from §601.4 and §804.1 (see APIL-17 and APIL-21, and docs/demo-image.md).
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_UI_LANGUAGE=en \
    MSBUILDDISABLENODEREUSE=1

# The native toolchain of NativeAOT (clang and the linker, from build-base), the static zlib it links in, and what
# StaticOpenSslLinking needs: the OpenSSL headers and static libraries, and cmake to compile .NET's OpenSSL shim.
RUN apk add --no-cache clang build-base cmake zlib-dev zlib-static openssl-dev openssl-libs-static

WORKDIR /src
COPY . .

# The demo references the package Neemle.ApiLite from artifacts/ and nothing else of the repository (demo guard), so the
# package is packed first, exactly as stage 2 of docker/test/run.sh does. The demo is published with NativeAOT as a
# static executable (StaticExecutable) for musl, with the culture-invariant globalization a static binary has (no ICU).
# demo/Directory.Build.props does not import the repository's, so the repository's TreatWarningsAsErrors does not reach
# the demo: the publish asks for it itself, and a trim or AOT warning fails the build. A warning of the native compile
# does not (APIL-228): CI reads the whole publish output and fails at any warning (tests/AotValidationProbe/warnings.sh,
# job 6 curl-prod). The NuGet audit warnings are exempt, as in the repository's file; %3B is the escaped semicolon of an
# MSBuild list.
# OpenSSL is linked into the executable (StaticOpenSslLinking). Without it .NET loads libssl at run time, which a static
# musl executable cannot do, and the process ends at the first hash, signature, random number of
# System.Security.Cryptography or TLS connection (APIL-227; tests/AotOpenSslProbe).
# For that, the publish compiles .NET's OpenSSL shim, C sources of the SDK's NativeAOT package, which print three
# warnings of their own (.NET 10, APIL-228). The file /tmp/openssl-shim.cmake silences them:
#   - cmake: "Manually-specified variables were not used by the project: CLR_CMAKE_TARGET_UNIX", which .NET's script
#     passes and the shim never reads. The file reads that one variable; any other unused one still warns.
#   - clang: -Wunused-value, switched off for pal_ssl.c alone, where two unused parameters are cast with (void*)
#     (lines 1020 and 1021). Every other file of the shim keeps the warning.
# It reaches the shim's cmake configure only, through CMAKE_EXTRA_ARGS, which .NET's build-local.sh appends to that one
# command and nothing else reads. No first-party code and no other compile is touched, and no NoWarn is set. Should a
# later SDK stop reading the variable or print another warning, the CI gate fails.
# The runtime identifier follows the machine that builds: x64 for the production image (the CI runner), arm64 so that
# the same Dockerfile builds on an arm64 Docker host (NativeAOT cannot cross-compile under emulation).
RUN dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 \
 && case "$(uname -m)" in \
      x86_64) rid=linux-musl-x64 ;; \
      aarch64) rid=linux-musl-arm64 ;; \
      *) echo "no musl runtime identifier for $(uname -m)" >&2; exit 1 ;; \
    esac \
 && printf '%s\n' 'if(CLR_CMAKE_TARGET_UNIX)' 'endif()' \
      'set_source_files_properties(pal_ssl.c PROPERTIES COMPILE_OPTIONS -Wno-unused-value)' > /tmp/openssl-shim.cmake \
 && CMAKE_EXTRA_ARGS=-DCMAKE_PROJECT_INCLUDE=/tmp/openssl-shim.cmake \
    dotnet publish demo/ApiLiteDemo.csproj -c Release -r "$rid" -p:PublishAot=true -p:StaticExecutable=true \
      -p:StaticOpenSslLinking=true -p:InvariantGlobalization=true -p:TreatWarningsAsErrors=true \
      -p:WarningsNotAsErrors='NU1901%3BNU1902%3BNU1903%3BNU1904' -o /out

# The build fails when the executable is not static: no program interpreter (PT_INTERP) and no needed library
# (DT_NEEDED). A dynamic binary would not start in the scratch image below.
RUN readelf -lW /out/ApiLiteDemo > /tmp/program-headers.txt \
 && readelf -dW /out/ApiLiteDemo > /tmp/dynamic-section.txt \
 && if grep -E 'INTERP|NEEDED' /tmp/program-headers.txt /tmp/dynamic-section.txt; then \
      echo "/out/ApiLiteDemo is not a fully static executable" >&2; exit 1; \
    fi

FROM scratch AS final

WORKDIR /app
# The one file of the image. The debug symbols and the static-web-assets manifest of the publish folder stay behind.
COPY --from=build /out/ApiLiteDemo ./ApiLiteDemo

# A scratch image has no passwd file, so the user is a number. Port 8080 needs no privilege.
USER 1654
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

# No shell and no curl here: the demo probes itself (demo/Health.cs) and answers with its exit code.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 CMD ["./ApiLiteDemo", "--health"]

ENTRYPOINT ["./ApiLiteDemo"]
