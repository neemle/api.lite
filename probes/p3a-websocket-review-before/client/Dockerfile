# APIL-227 (probe, never merge): runs one test of the section 803 review. The wrapper adds the line pass.txt reads.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

WORKDIR /src
COPY Client.csproj Program.cs ./
RUN dotnet publish Client.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine

WORKDIR /app
COPY --from=build /out ./
USER 1654
ENTRYPOINT ["sh", "-c", "dotnet /app/Client.dll && echo 'PASS review-backlog-close' || { echo 'FAIL review-backlog-close'; exit 1; }"]
