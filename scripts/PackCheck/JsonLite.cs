using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

// Neemle.JsonLite is a declared dependency restored from the committed feed nuget-local/ (the nuget.org package, byte
// for byte). Its emitter returns Neemle.CSharpComposer nodes the api.lite generator renders, so both must pin the same
// Composer: the package in nuget-local/ is the one checked, together with the provenance record beside it.
internal static class JsonLite
{
    const string Code = "JSONLITE_SOURCE";

    // The number of planted records the self-test refused (0 when the package is missing or the record was refused).
    public static int Check(string root, string version, string composer, List<string> failures)
    {
        var nupkg = Path.Combine(root, "nuget-local", $"Neemle.JsonLite.{version}.nupkg");
        if (!File.Exists(nupkg))
        {
            failures.Add($"JSONLITE_PACKAGE {nupkg} is missing (ApiLiteJsonLiteVersion {version})");
            return 0;
        }
        var bytes = File.ReadAllBytes(nupkg);
        var source = Path.Combine(root, "nuget-local", "Neemle.JsonLite.source");
        var lines = SourceRecord.ReadLines(source);
        var before = failures.Count;
        CheckRecord(new SourceRecord(Code, source, lines), version, bytes, failures);
        var target = new PlantTarget(Code, source, lines, ["version", "sha256", "sha512", "commit"],
            (record, found) => CheckRecord(record, version, bytes, found));
        var planted = failures.Count != before ? 0 : SourceRecordPlants.SelfTest(target, failures);
        CheckEmitter(bytes, version, composer, failures);
        return planted;
    }

    // What the record says about the package: its version, the SHA-256 and SHA-512 of the nupkg and the commit the
    // package's nuspec names. The library= and command= lines are notes for a reader and are compared with nothing.
    static void CheckRecord(SourceRecord record, string version, byte[] nupkg, List<string> failures)
    {
        record.Expect("version", version, "expected", failures);
        record.ExpectDigests(nupkg, failures);
        record.ExpectCommit(Nuspec.RepositoryCommit(nupkg), failures);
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
