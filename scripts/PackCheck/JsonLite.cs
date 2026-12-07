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
    // The package the restore of this run left in `cache` (null: the cache RestoreCache names) must be the committed
    // one, byte for byte: the build used the cache copy, so the record and the emitter checked here are about it.
    public static int Check(string root, string version, string composer, List<string> failures, string? cache = null)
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
        var held = failures.Count == before;
        var target = new PlantTarget(Code, source, lines, ["version", "sha256", "sha512", "commit"],
            (record, found) => CheckRecord(record, version, bytes, found));
        var planted = held ? SourceRecordPlants.SelfTest(target, failures) : 0;
        if (held) CheckEmitter(bytes, version, composer, failures);
        CheckRestored(nupkg, bytes, cache ?? RestoreCache.Folder(), version, failures);
        return planted;
    }

    // The restored package of this run is there and equal to the committed one (fails closed when it is missing).
    static void CheckRestored(string nupkg, byte[] committed, string cache, string version, List<string> failures)
    {
        var restored = Path.Combine(cache, "neemle.jsonlite", version, $"neemle.jsonlite.{version}.nupkg");
        if (!File.Exists(restored))
            failures.Add($"JSONLITE_RESTORED {restored} is missing: the restore of Neemle.JsonLite {version} left no "
                + "package to compare the committed one with");
        else if (!File.ReadAllBytes(restored).AsSpan().SequenceEqual(committed))
            failures.Add($"JSONLITE_CACHE {restored} is not the committed {nupkg}: the build used another package "
                + "than the one this record and this emitter check describe");
    }

    // What the record says about the package: its version, the SHA-256 and SHA-512 of the nupkg and the commit the
    // package's nuspec names. The library= and command= lines are notes for a reader and are compared with nothing. The
    // emitter is looked at only when the record held: the archive that failed a digest is not opened.
    static void CheckRecord(SourceRecord record, string version, byte[] nupkg, List<string> failures)
    {
        var before = failures.Count;
        record.Expect("version", version, "expected", failures);
        record.ExpectDigests(nupkg, failures);
        if (failures.Count != before) return;
        if (Nuspec.Checked(record, "Neemle.JsonLite", version, nupkg, failures) is not { } root) return;
        record.ExpectCommit(Nuspec.RepositoryCommit(root), failures);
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
