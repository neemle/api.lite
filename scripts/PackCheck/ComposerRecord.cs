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

    public static void Check(string root, string version, List<string> failures)
    {
        var restored = RestoredPackage(version);
        if (!File.Exists(restored))
        {
            failures.Add($"COMPOSER_RESTORED {restored} is missing: the restore of Neemle.CSharpComposer {version} "
                + "left no package to compare the record with");
            return;
        }
        var bytes = File.ReadAllBytes(restored);
        var source = Path.Combine(root, "nuget-local", "Neemle.CSharpComposer.source");
        var lines = SourceRecord.ReadLines(source);
        var before = failures.Count;
        CheckRecord(new SourceRecord(Code, source, lines), version, bytes, failures);
        if (failures.Count == before)
            SourceRecordPlants.SelfTest(new PlantTarget(Code, source, lines, ["version", "sha256", "sha512", "license"],
                (record, found) => CheckRecord(record, version, bytes, found)), failures);
    }

    // The version, the licence the nuspec of the package names and the SHA-256 and SHA-512 of the nupkg.
    static void CheckRecord(SourceRecord record, string version, byte[] nupkg, List<string> failures)
    {
        record.Expect("version", version, "expected", failures);
        record.ExpectDigests(nupkg, failures);
        var license = Nuspec.Root(nupkg).Descendants().FirstOrDefault(e => e.Name.LocalName == "license")?.Value;
        record.Expect("license", license ?? "(none)", "the package's nuspec says", failures);
    }

    static string RestoredPackage(string version)
    {
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrEmpty(cache))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            cache = Path.Combine(home, ".nuget", "packages");
        }
        return Path.Combine(cache, "neemle.csharpcomposer", version, $"neemle.csharpcomposer.{version}.nupkg");
    }
}
