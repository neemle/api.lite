// APIL-227: one use of one API per process: those of System.Security.Cryptography the runtime of Neemle.ApiLite calls,
// Guid.NewGuid, which it calls beside them, and the start of an ASP.NET Core application that calls AddAuthentication,
// as an application with an AspNetAuthenticationProvider does. run.sh publishes this file through
// docker/demo/Dockerfile and runs each name in a container of its own, so an abort is that use's alone.

using System.Security.Cryptography;

var name = args.Length > 0 ? args[0] : "";
var data = new byte[32];
switch (name)
{
    case "random":
        RandomNumberGenerator.Fill(data);
        break;
    case "sha256":
        SHA256.HashData(data);
        break;
    case "hmac":
        HMACSHA256.HashData(data, data);
        break;
    case "hmac-incremental":
        using (var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, data))
        {
            mac.AppendData(data);
            mac.GetHashAndReset();
        }

        break;
    case "fixed-time":
        CryptographicOperations.FixedTimeEquals(data, data);
        break;
    case "zero-memory":
        CryptographicOperations.ZeroMemory(data);
        break;
    case "guid":
        Guid.NewGuid();
        break;
    case "add-authentication":
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication();
        await using (var app = builder.Build())
        {
            await app.StartAsync();
            await app.StopAsync();
        }

        break;
    default:
        Console.Error.WriteLine("unknown API name");
        return 2;
}

Console.WriteLine("ok " + name);
return 0;
