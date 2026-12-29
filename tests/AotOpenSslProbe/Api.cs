// APIL-227: one call of one API of System.Security.Cryptography per process, the ones the runtime of Neemle.ApiLite
// makes (and Guid.NewGuid, which it uses beside them). run.sh publishes this file through docker/demo/Dockerfile and
// runs each name in a container of its own, so an abort is that API's alone.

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
    default:
        Console.Error.WriteLine("unknown API name");
        return 2;
}

Console.WriteLine("ok " + name);
return 0;
