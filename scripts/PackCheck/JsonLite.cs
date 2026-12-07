using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

// Neemle.JsonLite is a declared dependency restored from nuget-local/ until it is published. Its emitter returns
// Neemle.CSharpComposer nodes the api.lite generator renders, so both must pin the same Composer: the package in
// nuget-local/ is the one checked, together with the provenance record beside it.
internal static class JsonLite
{
    const string Code = "JSONLITE_SOURCE";

    public static void Check(string root, string version, string composer, List<string> failures)
    {
        var nupkg = Path.Combine(root, "nuget-local", $"Neemle.JsonLite.{version}.nupkg");
        if (!File.Exists(nupkg))
        {
            failures.Add($"JSONLITE_PACKAGE {nupkg} is missing (ApiLiteJsonLiteVersion {version})");
            return;
        }
        var bytes = File.ReadAllBytes(nupkg);
        var source = Path.Combine(root, "nuget-local", "Neemle.JsonLite.source");
        var lines = SourceRecord.ReadLines(source);
        var before = failures.Count;
        CheckRecord(new SourceRecord(Code, source, lines), version, bytes, failures);
        if (failures.Count == before)
            SourceRecordPlants.SelfTest(new PlantTarget(Code, source, lines, ["version", "sha256", "sha512", "commit"],
                (record, found) => CheckRecord(record, version, bytes, found)), failures);
        CheckEmitter(bytes, version, composer, failures);
    }

    // What the record says about the package: the version and the SHA-256 of the nupkg.
    static void CheckRecord(SourceRecord record, string version, byte[] nupkg, List<string> failures)
    {
        record.Expect("version", version, "expected", failures);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(nupkg));
        record.Expect("sha256", sha, "the package is", failures);
    }

    static void CheckEmitter(byte[] nupkg, string version, string composer, List<string> failures)
    {
        using var zip = new ZipArchive(new MemoryStream(nupkg), ZipArchiveMode.Read);
        if (zip.GetEntry("analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll") is null)
            failures.Add("JSONLITE_EMIT the Neemle.JsonLite package carries no "
                + "analyzers/dotnet/cs/Neemle.JsonLite.Emit.dll for the generator to bind to");
        var entry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        var ns = doc.Root!.GetDefaultNamespace();
        var pinned = doc.Descendants(ns + "dependency")
            .FirstOrDefault(d => d.Attribute("id")?.Value == "Neemle.CSharpComposer")?.Attribute("version")?.Value;
        if (pinned != composer)
            failures.Add($"COMPOSER_LOCKSTEP Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned ?? "(none)"} "
                + $"and this repository pins {composer} (ApiLiteComposerVersion): the emitter's nodes would come from "
                + "a Composer the generator was not built against");
        else
            Console.WriteLine($"  Neemle.JsonLite {version} pins Neemle.CSharpComposer {pinned}, "
                + "the same as ApiLiteComposerVersion");
    }
}
