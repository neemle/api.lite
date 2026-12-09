using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackTlsLeakTests
{
    private const long LargestFile = 1 << 20;

    [Fact(DisplayName = "[APIL-173] the certificate and its key reach no file under the temp directory and no store")]
    public async Task The_certificate_stays_in_memory()
    {
        var started = DateTime.UtcNow.AddSeconds(-2);
        using var tls = LoopbackTls.Create();
        await using (var host = await LoopbackMcpHost.StartAsync(app => app.MapGet("/", () => "up"), tls))
        {
            using var client = new HttpClient(tls.CreateClientHandler());
            await client.GetStringAsync(host.BaseAddress);
        }

        Assert.Empty(FilesHolding(Secrets(tls.Certificate), started));
        Assert.Empty(StoresHolding(tls.Certificate));
    }

    private static byte[][] Secrets(X509Certificate2 certificate)
    {
        using var key = certificate.GetECDsaPrivateKey()!;
        return [certificate.RawData, key.ExportPkcs8PrivateKey(), key.ExportECPrivateKey()];
    }

    private static string[] FilesHolding(byte[][] secrets, DateTime since)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return
        [
            .. new DirectoryInfo(Path.GetTempPath()).EnumerateFiles("*", options)
                .Where(file => file.LastWriteTimeUtc >= since)
                .Where(file => Holds(file, secrets))
                .Select(file => file.FullName),
        ];
    }

    private static bool Holds(FileInfo file, byte[][] secrets)
    {
        byte[] content;
        try
        {
            if (file.Length is 0 or > LargestFile)
                return false;
            content = File.ReadAllBytes(file.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var pem = string.Concat(Encoding.ASCII.GetString(content).Where(c => !char.IsWhiteSpace(c)));
        return secrets.Any(secret => content.AsSpan().IndexOf(secret) >= 0 ||
            pem.Contains(Convert.ToBase64String(secret), StringComparison.Ordinal));
    }

    private static string[] StoresHolding(X509Certificate2 certificate)
    {
        var holding = new List<string>();
        foreach (var location in Enum.GetValues<StoreLocation>())
            foreach (var name in Enum.GetValues<StoreName>())
                if (StoreHolds(name, location, certificate))
                    holding.Add($"{location}/{name}");
        return [.. holding];
    }

    private static bool StoreHolds(StoreName name, StoreLocation location, X509Certificate2 certificate)
    {
        try
        {
            using var store = new X509Store(name, location);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var all = store.Certificates;
            var found = all.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false);
            try
            {
                return found.Count > 0;
            }
            finally
            {
                Release(found);
                Release(all);
            }
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static void Release(X509Certificate2Collection certificates)
    {
        foreach (var certificate in certificates)
            certificate.Dispose();
    }
}
