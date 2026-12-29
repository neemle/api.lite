# APIL-228 (probe, never merge). The server of this probe references the library's runtime project, so its build context
# is the repository (probes/bench.sh). The steps of probes/server.Dockerfile, plus what links OpenSSL into the executable
# the way docker/demo/Dockerfile of main does (APIL-227): without it a static musl binary ends at the first WebSocket
# handshake over HTTP/1.1 or the first hash.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_UI_LANGUAGE=en \
    MSBUILDDISABLENODEREUSE=1

RUN apk add --no-cache clang build-base cmake zlib-dev zlib-static openssl-dev openssl-libs-static

WORKDIR /src
COPY . .

# nuget.config names the folder artifacts/ as a source, so it has to exist.
RUN mkdir -p artifacts \
 && case "$(uname -m)" in \
      x86_64) rid=linux-musl-x64 ;; \
      aarch64) rid=linux-musl-arm64 ;; \
      *) echo "no musl runtime identifier for $(uname -m)" >&2; exit 1 ;; \
    esac \
 && dotnet publish probes/p3b-wsmessage-before/server/Server.csproj -c Release -r "$rid" -p:PublishAot=true \
      -p:StaticExecutable=true -p:StaticOpenSslLinking=true -p:InvariantGlobalization=true \
      -p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors='NU1901%3BNU1902%3BNU1903%3BNU1904' -o /out

RUN readelf -lW /out/Server > /tmp/program-headers.txt \
 && readelf -dW /out/Server > /tmp/dynamic-section.txt \
 && if grep -E 'INTERP|NEEDED' /tmp/program-headers.txt /tmp/dynamic-section.txt; then \
      echo "/out/Server is not a fully static executable" >&2; exit 1; \
    fi \
 && echo "/out/Server is a fully static executable"

FROM scratch AS final

WORKDIR /app
COPY --from=build /out/Server ./Server
USER 1654
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["./Server"]
