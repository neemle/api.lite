# The image every test stage of docker/test/run.sh runs in (see docs/testing.md); run.sh names it (docs/testing.md,
# "The test image name").
# The FROM line below is the one place the SDK is named: the base is pinned by the digest of the multi-arch manifest
# list behind the tag, which is there for the reader; Docker pulls the digest. docs/testing.md says how to move it.
FROM mcr.microsoft.com/dotnet/sdk:10.0.302@sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0

# The container runs as the host user's UID:GID (compose.yml), which has no home in the image. HOME and
# DOTNET_CLI_HOME point at a directory inside the container that any UID can write, so nothing the SDK keeps for
# itself lands in the repository. The NuGet package and HTTP caches live in the repository's .dev-data/ (gitignored)
# so a second run restores from disk.
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
    DOTNET_CLI_UI_LANGUAGE=en \
    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1 \
    MSBUILDDISABLENODEREUSE=1 \
    HOME=/home/apilite \
    DOTNET_CLI_HOME=/home/apilite \
    NUGET_PACKAGES=/src/.dev-data/nuget \
    NUGET_HTTP_CACHE_PATH=/src/.dev-data/nuget-http

RUN mkdir -p /home/apilite && chmod 1777 /home/apilite

WORKDIR /src
