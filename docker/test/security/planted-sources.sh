#!/usr/bin/env bash
# The planted sources of the SAST self-check (docker/test/sast.sh planted): one C# file per rule class the run must
# show, each holding a defect of that class, and the project that gives them the references of an ASP.NET Core
# application. Written into a folder of the stage's results, scanned by the same CodeQL, with the same suite and flags
# as the real scan,
# and never part of the repository's own sources. A class that does not fire on its plant means the suite, the rule pack
# or the extraction no longer carries that class, and the stage fails (docs/testing.md "SAST").
#
#   planted-sources.sh <folder>      writes the plant into <folder> (which must exist)
set -euo pipefail

[ "$#" -eq 1 ] && [ -d "$1" ] || { echo "usage: planted-sources.sh <existing folder>" >&2; exit 2; }
readonly dest="$1"

cat > "$dest/Planted.csproj" << 'PLANT'
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
PLANT

# Injection and dataflow: a request value reaches a SQL command text and a process start.
cat > "$dest/PlantedInjection.cs" << 'PLANT'
using System.Data.Common;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

public static class PlantedInjection
{
    public static void Map(WebApplication app, DbCommand command)
    {
        app.MapGet("/planted/sql", (HttpRequest request) =>
        {
            command.CommandText = "SELECT * FROM planted WHERE name = '" + request.Query["name"] + "'";
            return Results.Ok();
        });
        app.MapGet("/planted/run", (HttpRequest request) =>
        {
            Process.Start(request.Query["program"].ToString());
            return Results.Ok();
        });
    }
}
PLANT

# Hard-coded secrets: a literal password and a literal key.
cat > "$dest/PlantedSecret.cs" << 'PLANT'
using System.Net;
using System.Security.Cryptography;

public static class PlantedSecret
{
    public static NetworkCredential Credential() => new NetworkCredential("planted-user", "planted-password-1234");

    public static Aes KeyedAes()
    {
        var aes = Aes.Create();
        aes.Key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        return aes;
    }
}
PLANT

# Unsafe deserialization: the type to rebuild is named by the request, and the object is read from its body.
cat > "$dest/PlantedDeserialization.cs" << 'PLANT'
using System;
using System.Runtime.Serialization;
using System.Xml.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

public static class PlantedDeserialization
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/planted/xml", (HttpRequest request) =>
        {
            var type = Type.GetType(request.Query["type"].ToString())!;
            return Results.Ok(new XmlSerializer(type).Deserialize(request.Body));
        });
        app.MapPost("/planted/contract", (HttpRequest request) =>
        {
            var type = Type.GetType(request.Query["type"].ToString())!;
            return Results.Ok(new DataContractSerializer(type).ReadObject(request.Body));
        });
    }
}
PLANT

# Insecure cryptography: DES, and AES in ECB mode.
cat > "$dest/PlantedCrypto.cs" << 'PLANT'
using System.Security.Cryptography;

public static class PlantedCrypto
{
    public static SymmetricAlgorithm Weak() => DES.Create();

    public static byte[] Ecb(byte[] data)
    {
        using var aes = Aes.Create();
        aes.Mode = CipherMode.ECB;
        return aes.EncryptEcb(data, PaddingMode.PKCS7);
    }
}
PLANT
