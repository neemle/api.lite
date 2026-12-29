# APIL-226: the .NET client of the SOAP probe. dotnet-svcutil writes Reference.cs from Orders.wsdl while the image is
# built (the containers of the bench have no route out at run time); the case "served-wsdl" shows that file is byte for
# byte what the server serves. Probe packages only, never shipped: see the intake note on APIL-226.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_UI_LANGUAGE=en \
    DOTNET_ROLL_FORWARD=Major

# Every package is checked before it is used (rule 804.1): the tool's package against a committed SHA-512, the client's
# packages against the content hashes of packages.lock.json (locked mode fails on any other version or content).
COPY dotnet-svcutil.sha512 nuget.tool.config /locks/
RUN mkdir /pkg \
 && cd /pkg \
 && wget -q -O dotnet-svcutil.8.0.0.nupkg \
      https://api.nuget.org/v3-flatcontainer/dotnet-svcutil/8.0.0/dotnet-svcutil.8.0.0.nupkg \
 && sha512sum -c /locks/dotnet-svcutil.sha512 \
 && dotnet tool install dotnet-svcutil --version 8.0.0 --tool-path /tools --configfile /locks/nuget.tool.config

WORKDIR /gen
COPY Orders.wsdl ./
RUN sha256sum Orders.wsdl \
 && /tools/dotnet-svcutil Orders.wsdl --outputDir out --outputFile Reference.cs --namespace '*,Probe.Generated' \
      --noLogo \
 && find . -type f | sort \
 && cat out/Reference.cs

WORKDIR /src
COPY Client.csproj packages.lock.json Program.cs ./
RUN cp /gen/out/Reference.cs ./ \
 && dotnet restore Client.csproj --locked-mode \
 && dotnet publish Client.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine

WORKDIR /app
COPY --from=build /out ./
COPY Orders.wsdl ./
USER 1654
ENTRYPOINT ["dotnet", "/app/Client.dll"]
