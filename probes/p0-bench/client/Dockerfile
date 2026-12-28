# APIL-224: the client of the trivial probe, on the SDK image the server is built with, so the bench adds no image.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

WORKDIR /src
COPY Client.csproj Program.cs ./
RUN dotnet publish Client.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine

WORKDIR /app
COPY --from=build /out ./
USER 1654
ENTRYPOINT ["dotnet", "/app/Client.dll"]
