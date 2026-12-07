namespace PackCheck;

// Neemle.CSharpComposer is a direct dependency restored from nuget.org (nuget.config maps every id but the two it names
// there); the repository holds no copy of it and no lock file. nuget-local/Neemle.CSharpComposer.source is its
// committed integrity evidence (rulebook 804.1): the version, the licence and the SHA-256 and SHA-512 of the nupkg.
// PackCheck compares that record with the nupkg the restore of this run left in the package cache (NUGET_PACKAGES, else
// the user's ~/.nuget/packages): the package the build used. It does NOT compare the record with nuget.org (no network
// call) and cannot check a source commit (the nuspec names none). The version is the one ApiLiteComposerVersion holds.
internal static class ComposerRecord
{
    const string Code = "COMPOSER_SOURCE";

    // The number of planted records the self-test refused (0 when the record was refused or the package is missing).
    public static int Check(string root, string version, string cache, List<string> failures)
    {
        var restored = RestoredPackage(cache, version);
        if (!File.Exists(restored))
        {
            failures.Add($"COMPOSER_RESTORED {restored} is missing: the restore of Neemle.CSharpComposer {version} "
                + "left no package to compare the record with");
            return 0;
        }
        var bytes = File.ReadAllBytes(restored);
        var source = Path.Combine(root, "nuget-local", "Neemle.CSharpComposer.source");
        var lines = SourceRecord.ReadLines(source);
        var before = failures.Count;
        CheckRecord(new SourceRecord(Code, source, lines), version, bytes, failures);
        if (failures.Count != before) return 0;
        var target = new PlantTarget(Code, source, lines, ["version", "sha256", "sha512", "license"],
            (record, found) => CheckRecord(record, version, bytes, found));
        return SourceRecordPlants.SelfTest(target, failures);
    }

    // The version, the licence the nuspec of the package names and the SHA-256 and SHA-512 of the nupkg. The nuspec is
    // read only when the lines before held, and it must be the nuspec of this package (id and version) and name a
    // licence: a package with none, or an empty one, is refused whatever the record says.
    static void CheckRecord(SourceRecord record, string version, byte[] nupkg, List<string> failures)
    {
        var before = failures.Count;
        record.Expect("version", version, "expected", failures);
        record.ExpectDigests(nupkg, failures);
        if (failures.Count != before) return;
        if (Nuspec.Checked(record, "Neemle.CSharpComposer", version, nupkg, failures) is not { } root) return;
        var license = Nuspec.Value(root, "license");
        if (string.IsNullOrEmpty(license)) record.Refuse("the package's nuspec names no license", failures);
        else record.Expect("license", license, "the package's nuspec says", failures);
    }

    static string RestoredPackage(string cache, string version) =>
        Path.Combine(cache, "neemle.csharpcomposer", version, $"neemle.csharpcomposer.{version}.nupkg");
}
