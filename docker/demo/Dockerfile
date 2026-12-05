# The production image of the demo (docs/demo-image.md). Build from the repository root:
#   docker build -f docker/demo/Dockerfile -t apilite-demo:local .
# or run the root docker-compose.yml. Two stages: the SDK packs the library and publishes the demo, and the chiseled
# ASP.NET runtime image (Ubuntu, no shell, no package manager, no curl) holds only the published demo. §601.4 prefers a
# distroless final stage; the chiseled image is Microsoft's distroless one for .NET.
#
# The SDK on the first FROM line is the one docker/test/Dockerfile names (tests/shell/apil17-demo-image-policy.sh checks
# that the two digests are the same). The runtime of the final stage (the three ARG lines, split to keep the line short)
# is the version that SDK ships (10.0.10), by tag and by the digest of the multi-arch manifest list behind the tag;
# docs/demo-image.md says how to move both.
ARG ASPNET_IMAGE=mcr.microsoft.com/dotnet/aspnet
ARG ASPNET_TAG=10.0.10-noble-chiseled
ARG ASPNET_DIGEST=sha256:70d6f993bf715a031f027832a19cfb7f894df66c8b5eb40be0aaee820ad5d119

FROM mcr.microsoft.com/dotnet/sdk:10.0.302@sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0 \
    AS build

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

FROM ${ASPNET_IMAGE}:${ASPNET_TAG}@${ASPNET_DIGEST} AS final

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
