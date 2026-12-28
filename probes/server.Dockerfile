# APIL-224, probe bench (probe, never merge). The server of one probe, published by the steps of docker/demo/Dockerfile:
# the Alpine SDK, clang and static zlib, a fully static NativeAOT executable for musl, warnings as errors, a readelf
# check and an empty final image. The build context is the probe's folder (probes/<name>), of which only server/ is used.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_UI_LANGUAGE=en \
    MSBUILDDISABLENODEREUSE=1

RUN apk add --no-cache clang build-base zlib-dev zlib-static

WORKDIR /src
COPY server/ .

RUN case "$(uname -m)" in \
      x86_64) rid=linux-musl-x64 ;; \
      aarch64) rid=linux-musl-arm64 ;; \
      *) echo "no musl runtime identifier for $(uname -m)" >&2; exit 1 ;; \
    esac \
 && dotnet publish Server.csproj -c Release -r "$rid" -p:PublishAot=true -p:StaticExecutable=true \
      -p:InvariantGlobalization=true -p:TreatWarningsAsErrors=true \
      -p:WarningsNotAsErrors='NU1901%3BNU1902%3BNU1903%3BNU1904' -o /out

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
