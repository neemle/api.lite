using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

// Neemle.JsonLite is a declared dependency restored from nuget.org. Its emitter returns Neemle.CSharpComposer nodes the
// api.lite generator renders, so both must pin the same Composer: the package the restore left in the NuGet cache is
// the one checked.
internal static class JsonLite
{
    public static void Check(string version, string composer, List<string> failures)
    {
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrEmpty(cache))
            cache = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var nupkg = Path.Combine(cache, "neemle.jsonlite", version, $"neemle.jsonlite.{version}.nupkg");
        if (!File.Exists(nupkg)) { failures.Add($"JSONLITE_PACKAGE {nupkg} is missing (ApiLiteJsonLiteVersion {version})"); return; }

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
