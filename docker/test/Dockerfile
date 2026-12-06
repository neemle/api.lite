# The image every test stage of docker/test/run.sh runs in (see docs/testing.md); run.sh names it (docs/testing.md,
# "The test image name").
# The FROM line below names the SDK by its major version only (the project never pins an exact version): the tag
# floats within 10.0, so a rebuild picks up the latest patch. docs/testing.md says how a newer image is taken.
FROM mcr.microsoft.com/dotnet/sdk:10.0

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
