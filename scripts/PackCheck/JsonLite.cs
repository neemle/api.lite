using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

// Neemle.JsonLite is a declared dependency restored from nuget-local/ until it is published. Its emitter returns
// Neemle.CSharpComposer nodes the api.lite generator renders, so both must pin the same Composer: the package in
// nuget-local/ is the one checked, together with the provenance record beside it.
internal static class JsonLite
{
    public static void Check(string root, string version, string composer, List<string> failures)
    {
        var nupkg = Path.Combine(root, "nuget-local", $"Neemle.JsonLite.{version}.nupkg");
        if (!File.Exists(nupkg)) { failures.Add($"JSONLITE_PACKAGE {nupkg} is missing (ApiLiteJsonLiteVersion {version})"); return; }
        var source = Path.Combine(root, "nuget-local", "Neemle.JsonLite.source");
        var record = File.Exists(source)
            ? File.ReadAllLines(source).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        if (record.GetValueOrDefault("version") != version)
            failures.Add($"JSONLITE_SOURCE {source} records version {record.GetValueOrDefault("version") ?? "(none)"}, expected {version}");
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(nupkg)));
        if (record.GetValueOrDefault("sha256") != sha)
            failures.Add($"JSONLITE_SOURCE {source} records sha256 {record.GetValueOrDefault("sha256") ?? "(none)"}, the package is {sha}");

        using var zip = ZipFile.OpenRead(nupkg);
        if (zip.GetEntry("analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll") is null)
            failures.Add("JSONLITE_EMIT the Neemle.JsonLite package carries no analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll for the generator to bind to");
        var entry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        var ns = doc.Root!.GetDefaultNamespace();
        var pinned = doc.Descendants(ns + "dependency").FirstOrDefault(d => d.Attribute("id")?.Value == "Neemle.CSharpComposer")?.Attribute("version")?.Value;
        if (pinned != composer)
            failures.Add($"COMPOSER_LOCKSTEP Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned ?? "(none)"} and this repository pins {composer} (ApiLiteComposerVersion): the emitter's nodes would come from a Composer the generator was not built against");
        else Console.WriteLine($"  Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned}, the same as ApiLiteComposerVersion");
    }
}
