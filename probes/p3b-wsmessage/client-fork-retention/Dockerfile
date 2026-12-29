# APIL-227 (probe, never merge): the stock client, ClientWebSocket and HttpClient of the SDK, no package. Same image as
# the bench's own client, so the probe adds none.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

WORKDIR /src
COPY Client.csproj *.cs ./
RUN dotnet publish Client.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine

WORKDIR /app
COPY --from=build /out ./
USER 1654
ENTRYPOINT ["dotnet", "/app/Client.dll"]
