namespace PackCheck;

// What a record self-test needs: the record as written, the lines the check is meant to compare, and the check.
internal sealed record PlantTarget(
    string Code, string Path, string[] Lines, string[] Keys, Action<SourceRecord, List<string>> Check);

// The self-test of a package record check: each way a line can be wrong is planted in a copy of the real record
// (the line different, absent, written twice; the commit also malformed), and the check must refuse the copy with ONE
// failure that names the record's code, the line's key and the reason, while it accepts the real record. A check that
// compares fewer lines than the record carries is caught here, because the planted line is not refused.
internal static class SourceRecordPlants
{
    internal static void SelfTest(PlantTarget target, List<string> failures)
    {
        var bad = new List<string>();
        var accepted = new List<string>();
        target.Check(new SourceRecord(target.Code, target.Path, target.Lines), accepted);
        bad.AddRange(accepted.Select(f => "the real record was refused: " + f));
        var plants = Planted(target).ToList();
        foreach (var (name, lines, key, phrase) in plants) bad.AddRange(Refused(target, name, lines, key, phrase));
        foreach (var b in bad) failures.Add("SOURCE_RECORD_SELF_TEST " + target.Code + " " + b);
        if (bad.Count == 0)
            Console.WriteLine($"  {target.Code} self-test: {plants.Count} planted records refused for their own line, "
                + "the real record accepted");
    }

    // The planted record must fail the check once, on its own line and for its own reason.
    static List<string> Refused(PlantTarget target, string name, string[] lines, string key, string phrase)
    {
        var found = new List<string>();
        target.Check(new SourceRecord(target.Code, target.Path, lines), found);
        var head = $"{target.Code} {target.Path} records {key} ";
        if (found.Count == 1 && found[0].StartsWith(head, StringComparison.Ordinal) && found[0].Contains(phrase))
            return [];
        return [$"{name}: expected one refusal of line '{key}' saying '{phrase}', got {found.Count}: "
            + string.Join(" | ", found)];
    }

    static IEnumerable<(string Name, string[] Lines, string Key, string Phrase)> Planted(PlantTarget target)
    {
        foreach (var key in target.Keys)
        {
            var value = ValueOf(target.Lines, key);
            var other = Other(value);
            var different = key == "commit" ? "the package's nuspec names" : $"records {key} {other}";
            yield return ($"{key} different", Replace(target.Lines, key, other), key, different);
            yield return ($"{key} absent", Drop(target.Lines, key), key, "(none)");
            yield return ($"{key} twice", Twice(target.Lines, key), key, $"{value} and {value}");
            if (key != "commit") continue;
            foreach (var (what, text) in Malformed(value))
                yield return ($"commit {what}", Replace(target.Lines, key, text), key,
                    "40 lowercase hexadecimal digits");
        }
    }

    // A commit that is not 40 lowercase hexadecimal digits: short, long, not hexadecimal, upper case, empty.
    static (string What, string Text)[] Malformed(string commit) =>
    [
        ("of 7 digits", commit[..7]),
        ("of 41 digits", commit + "0"),
        ("with a non-hexadecimal digit", "g" + commit[1..]),
        ("in upper case", commit.ToUpperInvariant()),
        ("empty", ""),
    ];

    // The same shape with another first character: a lower-case hexadecimal digit and a base-64 digit both stay valid.
    static string Other(string value) => (value[0] == 'a' ? 'b' : 'a') + value[1..];

    static string ValueOf(string[] lines, string key) =>
        lines.Single(l => l.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..];

    static string[] Replace(string[] lines, string key, string value) => lines
        .Select(l => l.StartsWith(key + "=", StringComparison.Ordinal) ? key + "=" + value : l).ToArray();

    static string[] Drop(string[] lines, string key) =>
        lines.Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal)).ToArray();

    static string[] Twice(string[] lines, string key) => lines
        .SelectMany(l => l.StartsWith(key + "=", StringComparison.Ordinal) ? new[] { l, l } : new[] { l }).ToArray();
}
