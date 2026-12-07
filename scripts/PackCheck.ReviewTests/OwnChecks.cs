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
}
