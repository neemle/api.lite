namespace PackCheck;

// The self-test of the wiring: that Package.Verify RUNS the two source-record checks, with their own self-tests, and
// fails closed. A record check can be right and still never be asked (its call dropped from Package.Verify), its
// self-test never run, or a missing restored package accepted; none of those shows in a run on the real tree, which
// passes either way. So Package.Verify is run here over copies of the real nuget-local/ folder and the real nupkg:
//   - the real records and the real restore cache: no failure, and both record self-tests refused planted records
//     (a count of 0 means the self-test did not run);
//   - a restore cache without the Composer package: exactly one COMPOSER_RESTORED failure (fail closed);
//   - one line of the Composer record, then one of the JsonLite record, written wrong: exactly one failure of that
//     record, on that line (the check ran at all).
internal static class SourceWiring
{
    internal static void SelfTest(string root, string nupkg, Pins pins, List<string> failures)
    {
        var temp = Directory.CreateTempSubdirectory("packcheck-wiring-");
        List<string> bad;
        try { bad = Scenarios(root, nupkg, pins, temp.FullName); }
        finally { temp.Delete(true); }
        foreach (var b in bad) failures.Add("SOURCE_WIRING_SELF_TEST " + b);
        if (bad.Count == 0)
            Console.WriteLine("  source wiring self-test: both record checks and their self-tests run, a missing "
                + "restored Composer package and a wrong line of either record are refused");
    }

    static List<string> Scenarios(string root, string nupkg, Pins pins, string temp)
    {
        var cache = RestoreCache.Folder();
        var real = Copy(root, Path.Combine(temp, "real"));
        var bad = new List<string>();
        var (jsonLite, composer, found) = Run(real, nupkg, pins, cache);
        bad.AddRange(found.Select(f => "the real records were refused: " + f));
        if (jsonLite == 0) bad.Add("the JSONLITE_SOURCE self-test did not run: no planted record was refused");
        if (composer == 0) bad.Add("the COMPOSER_SOURCE self-test did not run: no planted record was refused");
        var empty = Directory.CreateDirectory(Path.Combine(temp, "empty-cache")).FullName;
        bad.AddRange(Expect("a restore cache without the Composer package", "COMPOSER_RESTORED ", "is missing",
            Run(real, nupkg, pins, empty).Failures));
        bad.AddRange(Wrong(root, Path.Combine(temp, "composer"), ("Neemle.CSharpComposer.source", "COMPOSER_SOURCE"),
            nupkg, pins));
        bad.AddRange(Wrong(root, Path.Combine(temp, "jsonlite"), ("Neemle.JsonLite.source", "JSONLITE_SOURCE"),
            nupkg, pins));
        return bad;
    }

    // The sha256 line of a record written wrong in a copy of the folder: the one failure must be that record's.
    static IEnumerable<string> Wrong(
        string root, string folder, (string File, string Code) record, string nupkg, Pins pins)
    {
        Copy(root, folder);
        var path = Path.Combine(folder, "nuget-local", record.File);
        File.WriteAllLines(path, File.ReadAllLines(path).Select(l => l.StartsWith("sha256=", StringComparison.Ordinal)
            ? "sha256=" + SourceRecordPlants.Other(l["sha256=".Length..]) : l));
        return Expect($"the sha256 line of {record.File} written wrong", record.Code + " ", "records sha256 ",
            Run(folder, nupkg, pins, RestoreCache.Folder()).Failures);
    }

    // What Package.Verify answers over `folder` with the restore cache `cache`, its own output left out of the log.
    static (int JsonLite, int Composer, List<string> Failures) Run(string folder, string nupkg, Pins pins, string cache)
    {
        var failures = new List<string>();
        var log = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            var (jsonLite, composer) = Package.Verify(folder, nupkg, pins, cache, failures);
            return (jsonLite, composer, failures);
        }
        finally { Console.SetOut(log); }
    }

    static IEnumerable<string> Expect(string what, string head, string phrase, List<string> failures)
    {
        if (failures.Count == 1 && failures[0].StartsWith(head, StringComparison.Ordinal)
            && failures[0].Contains(phrase))
            return [];
        return [$"{what}: expected one failure starting '{head}' and saying '{phrase}', got {failures.Count}: "
            + string.Join(" | ", failures)];
    }

    // A copy of the nuget-local/ folder, the only part of the tree the record checks read.
    static string Copy(string root, string destination)
    {
        var target = Directory.CreateDirectory(Path.Combine(destination, "nuget-local")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(root, "nuget-local")))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return destination;
    }
}
