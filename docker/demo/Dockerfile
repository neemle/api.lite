# The production image of the demo (docs/demo-image.md). Build from the repository root:
#   docker build -f docker/demo/Dockerfile -t apilite-demo:local .
# or run the root docker-compose.yml. Two stages: the SDK packs the library and publishes the demo, and the chiseled
# ASP.NET runtime image (Ubuntu, no shell, no package manager, no curl) holds only the published demo. §601.4 prefers a
# distroless final stage; the chiseled image is Microsoft's distroless one for .NET.
#
# Both images are named by the major version only (the project never pins an exact version): the tags float within
# 10.0, so a rebuild takes the latest patch of the SDK and of the runtime. The SDK is the one docker/test/Dockerfile
# names too (tests/shell/apil17-demo-image-policy.sh checks that the two tags are the same).
# Floating major tags without a digest are the owner's decision, a deviation from §601.4 and §804.1 (see APIL-17 and
# APIL-21, and docs/demo-image.md).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_UI_LANGUAGE=en \
    MSBUILDDISABLENODEREUSE=1

WORKDIR /src
COPY . .

# The demo references the package Neemle.ApiLite from artifacts/ and nothing else of the repository (demo guard), so the
# package is packed first, exactly as stage 2 of docker/test/run.sh does. The demo is published for the JIT runtime of
# the final image: PublishAot is switched off here only, the demo project keeps it for its own NativeAOT publish.
RUN dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 \
 && dotnet publish demo/ApiLiteDemo.csproj -c Release -p:PublishAot=false -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final

WORKDIR /app
COPY --from=build /out/ .

# The chiseled image defines APP_UID (1654), a user with no shell and no home. Port 8080 needs no privilege.
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080

# No shell and no curl here: the demo probes itself (demo/Health.cs) and answers with its exit code.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 CMD ["./ApiLiteDemo", "--health"]

ENTRYPOINT ["./ApiLiteDemo"]
