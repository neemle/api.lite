using System.Text;
using Neemle.ApiLite.Tests;
using PackCheck;

// APIL-60 (section 803 round 1): rows of our own beside the reviewer's, for the parts of a fix the reviewer's rows do
// not reach. They share the helpers of the reviewer's file (the fixture, the package builders) and run with it.
internal static partial class ReviewTests
{
    private static (string Name, Action Run)[] OwnRows() =>
    [
        ("own-double-nuspec", DoubleNuspec),
        ("own-json-corrupt-nupkg", JsonCorruptNupkg),
        ("own-failed-digest-skips-archive", FailedDigestSkipsArchive),
        ("own-other-of-an-empty-value", OtherOfEmpty),
        ("own-locals-are-distinct", LocalsAreDistinct),
        ("own-strings-of-two-slots-may-repeat", StringsOfTwoSlots),
        ("own-composer-id-alone", ComposerIdAlone),
        ("own-json-id-alone", JsonIdAlone),
        ("own-composer-version-alone", ComposerVersionAlone),
        ("own-version-is-not-a-prefix", VersionIsNotAPrefix),
        ("own-json-package-of-the-same-length", JsonPackageOfTheSameLength),
        ("own-independent-names-every-fault", IndependentNamesEveryFault),
        ("own-a-comma-before-the-arm-is-a-fault", CommaBeforeTheArm),
    ];

    static void DoubleNuspec()
    {
        using var f = new Fixture();
        f.WriteComposer(Zip(("a.nuspec", "<package/>"), ("b.nuspec", "<package/>")));
        var errors = f.CheckComposer();
        Assert(errors.Count == 1 && errors[0].Contains("holds 2 nuspec entries"),
            "Two nuspec entries were not refused as one failure: " + string.Join(" | ", errors));
    }

    static void JsonCorruptNupkg()
    {
        using var f = new Fixture();
        f.WriteJson(Encoding.UTF8.GetBytes("not a zip archive"));
        var errors = f.CheckJson();
        var refused = errors.Any(e => e.StartsWith("JSONLITE_SOURCE", StringComparison.Ordinal)
            && e.Contains("cannot be read"));
        Assert(refused,
            "A corrupt Neemle.JsonLite package was not refused as a failure of its record: "
            + string.Join(" | ", errors));
    }

    static void FailedDigestSkipsArchive()
    {
        using var f = new Fixture();
        f.WriteComposer(Encoding.UTF8.GetBytes("not a zip archive"));
        var path = Path.Combine(f.Root, "nuget-local", ComposerId + ".source");
        File.WriteAllLines(path, File.ReadAllLines(path)
            .Select(l => l.StartsWith("sha256=", StringComparison.Ordinal) ? "sha256=" + new string('0', 64) : l));
        var errors = f.CheckComposer();
        Assert(errors.Count == 1 && errors[0].Contains("records sha256"),
            "An archive whose digest failed was opened: " + string.Join(" | ", errors));
    }

    static void OtherOfEmpty()
    {
        var other = SourceRecordPlants.Other("");
        Assert(other.Length > 0, "The other value of an empty value is empty (or the call threw)");
        Assert(SourceRecordPlants.Other(other) != other, "The other value of a value is that value");
    }

    static void LocalsAreDistinct()
    {
        var t = new ExactTemplate("§l_a , §l_b");
        Assert(t.Mismatch(GeneratedText.Code("__a1, __b1"), 0) is null, "BASELINE rejected");
        Assert(t.Mismatch(GeneratedText.Code("__a1, __a1"), 0) is not null,
            "Two different local placeholders were matched by the same local");
    }

    static void StringsOfTwoSlots()
    {
        var t = new ExactTemplate("§s_a , §s_b");
        Assert(t.Mismatch(GeneratedText.Code("\"same\", \"same\""), 0) is null,
            "Two different string placeholders were refused for the same string");
        Assert(t.Mismatch(GeneratedText.Code("\"one\", \"\\u0074wo\""), 0) is not null,
            "An escaped string was accepted");
    }

    // APIL-60 (QA F3 of 4d90753): the rows above change a package's id and version together, so neither half of the
    // check of the nuspec was pinned alone. One package is wrong in one half; the failure names that half only.
    static void ComposerIdAlone()
    {
        using var f = new Fixture();
        f.WriteComposer(Package(ComposerId, ComposerVersion));
        Clean(f.CheckComposer(), "BASELINE Composer");
        f.WriteComposer(Package("Other.Package", ComposerVersion));
        AssertNuspecFault(f.CheckComposer(), "id", "Other.Package");
    }

    static void JsonIdAlone()
    {
        using var f = new Fixture();
        f.WriteJson(Package(JsonId, Version));
        Clean(f.CheckJson(), "BASELINE JSON");
        f.WriteJson(Package("Other.Package", Version));
        AssertNuspecFault(f.CheckJson(), "id", "Other.Package");
    }

    static void ComposerVersionAlone()
    {
        using var f = new Fixture();
        f.WriteComposer(Package(ComposerId, "9.9.9"));
        AssertNuspecFault(f.CheckComposer(), "version", "9.9.9");
    }

    // A version that starts with the record's, or that the record's starts with, is another version.
    static void VersionIsNotAPrefix()
    {
        foreach (var other in new[] { ComposerVersion + "0", ComposerVersion[..^2] })
        {
            using var f = new Fixture();
            f.WriteComposer(Package(ComposerId, other));
            AssertNuspecFault(f.CheckComposer(), "version", other);
        }
    }

    // The failure of the nuspec's `name` with that value, and no failure of the other half.
    static void AssertNuspecFault(List<string> errors, string name, string value)
    {
        var half = errors.Where(e => e.Contains("nuspec says", StringComparison.Ordinal)).ToList();
        Assert(half.Count == 1 && half[0].Contains($"says {name} {value},", StringComparison.Ordinal),
            $"A package wrong in its {name} alone ({value}) was not refused for it alone: "
            + string.Join(" | ", errors));
    }

    // The restored package is compared byte for byte: one of the same length with other bytes is refused.
    static void JsonPackageOfTheSameLength()
    {
        using var f = new Fixture();
        byte[] committed = Package(JsonId, Version, payload: "emitter bytes A");
        byte[] other = Package(JsonId, Version, payload: "emitter bytes B");
        Assert(other.Length == committed.Length && !other.AsSpan().SequenceEqual(committed),
            "FIXTURE: the two packages must have one length and different bytes");
        f.WriteJson(committed);
        Clean(f.CheckJson(), "BASELINE JSON");
        f.WriteCache(JsonId, Version, other);
        var errors = f.CheckJson();
        Assert(errors.Any(e => e.StartsWith("JSONLITE_CACHE", StringComparison.Ordinal)),
            "A restored package of the committed one's length and other bytes was accepted: "
            + string.Join(" | ", errors));
    }

    // Independent returns the fault of each of the three checks that has one, not the first: with two faults, two.
    static void IndependentNamesEveryFault()
    {
        var sample = Sample();
        Assert(MaterializedToolCheck.Independent(sample) is { Count: 0 }, "The real text has an independent fault");
        var one = ReplaceOnce(sample, Arm, Arm.Replace("MaterializedPickTool", "Other"));
        Assert(MaterializedToolCheck.Independent(one) is { Count: 1 }, "A text with one fault has not exactly one");
        var two = ReplaceOnce(one, "McpToolSpec[]", "McpToolSpecX[]");
        var faults = MaterializedToolCheck.Independent(two);
        Assert(faults is { Count: 2 }, "A text with two independent faults was not reported with both: "
            + string.Join(" | ", faults ?? []));
    }

    // APIL-60 (QA F4 of 4d90753): a switch whose body starts with a comma has an empty arm before the wrapper's; the
    // check returns a fault for it, as for every other arm that is no plain constant pattern, and never throws.
    static void CommaBeforeTheArm()
    {
        var text = ReplaceOnce(Sample(), "{\n    " + Arm, "{\n    ,\n    " + Arm);
        var faults = MaterializedToolCheck.Faults(text);
        var mismatch = MaterializedToolCheck.DispatchMismatch;
        Assert(faults.Count == 1 && faults[0].StartsWith(mismatch, StringComparison.Ordinal),
            "A comma before the wrapper's arm was not refused as a dispatch mismatch: " + string.Join(" | ", faults));
    }
}
