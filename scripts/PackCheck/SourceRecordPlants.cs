namespace PackCheck;

// The self-test of a package record check: each way a line can be wrong is planted in a copy of the real record
// (the line different, absent, written twice; the commit also malformed), and the check must refuse the copy with ONE
// failure that names the record's code, the line's key and the reason, while it accepts the real record. A check that
// compares fewer lines than the record carries is caught here, because the planted line is not refused.
internal static class SourceRecordPlants
{
    // The number of planted records refused; 0 when a plant was not refused or the real record was.
    internal static int SelfTest(PlantTarget target, List<string> failures)
    {
        var bad = new List<string>();
        var accepted = new List<string>();
        target.Check(new SourceRecord(target.Code, target.Path, target.Lines), accepted);
        bad.AddRange(accepted.Select(f => "the real record was refused: " + f));
        var plants = Planted(target).ToList();
        foreach (var (name, lines, key, phrase) in plants) bad.AddRange(Refused(target, name, lines, key, phrase));
        foreach (var b in bad) failures.Add("SOURCE_RECORD_SELF_TEST " + target.Code + " " + b);
        if (bad.Count != 0) return 0;
        Console.WriteLine($"  {target.Code} self-test: {plants.Count} planted records refused for their own line, "
            + "the real record accepted");
        return plants.Count;
    }

    // The planted record must fail the check once, on its own line and for its own reason: the failure is the record's
    // code and path, `records <key> `, and then, as one structured text, what the line shows and why it is refused
    // (the phrase). It is read after the head, so a path or a value that happens to hold the phrase proves nothing.
    static List<string> Refused(PlantTarget target, string name, string[] lines, string key, string phrase)
    {
        var found = new List<string>();
        target.Check(new SourceRecord(target.Code, target.Path, lines), found);
        var head = $"{target.Code} {target.Path} records {key} ";
        if (found.Count == 1 && found[0].StartsWith(head, StringComparison.Ordinal)
            && found[0][head.Length..].StartsWith(phrase, StringComparison.Ordinal))
            return [];
        return [$"{name}: expected one refusal of line '{key}' saying '{phrase}', got {found.Count}: "
            + string.Join(" | ", found)];
    }

    // What each kind of wrong line shows after `records <key> ` and the reason that follows it: the line different
    // shows the other value, absent shows (none), twice shows the value twice, and a malformed commit shows itself.
    static IEnumerable<(string Name, string[] Lines, string Key, string Phrase)> Planted(PlantTarget target)
    {
        foreach (var key in target.Keys)
        {
            var value = ValueOf(target.Lines, key);
            var other = Different(key, value);
            var reason = key == "commit" ? "expected one commit of 40 lowercase hexadecimal digits" : Reason(key);
            yield return ($"{key} different", Replace(target.Lines, key, other), key, $"{other}, {Reason(key)}");
            yield return ($"{key} absent", Drop(target.Lines, key), key, $"(none), {reason}");
            yield return ($"{key} twice", Twice(target.Lines, key), key, $"{value} and {value}, {reason}");
            if (key != "commit") continue;
            foreach (var (what, text) in Malformed(value))
                yield return ($"commit {what}", Replace(target.Lines, key, text), key, $"{text}, {reason}");
        }
    }

    // Why the line of a key is refused: what the check compares it with.
    static string Reason(string key) => key switch
    {
        "version" => "expected",
        "sha256" or "sha512" => "the package is",
        "license" => "the package's nuspec says",
        _ => "the package's nuspec names",
    };

    // A commit that is not 40 lowercase hexadecimal digits: short, long, not hexadecimal, upper case, empty. The upper
    // case one takes an uppercase letter whatever the commit holds (a commit of digits has no letter to raise).
    static (string What, string Text)[] Malformed(string commit) =>
    [
        ("of 7 digits", commit[..7]),
        ("of 41 digits", commit + "0"),
        ("with a non-hexadecimal digit", "g" + commit[1..]),
        ("in upper case", "A" + commit[1..]),
        ("empty", ""),
    ];

    // The value of the line `key` written as another value of the same kind: a version is still a version (its last
    // digit changes: 1.2.3 is 1.2.4), anything else changes its first character.
    static string Different(string key, string value) => key == "version" ? NextDigit(value) : Other(value);

    static string NextDigit(string version)
    {
        var at = version.LastIndexOfAny("0123456789".ToCharArray());
        if (at < 0) return Other(version);
        var digit = version[at] == '9' ? '8' : (char)(version[at] + 1);
        return version[..at] + digit + version[(at + 1)..];
    }

    // The same shape with another first character: a lower-case hexadecimal digit and a base-64 digit both stay valid.
    internal static string Other(string value) => value.Length == 0 ? "a" : (value[0] == 'a' ? 'b' : 'a') + value[1..];

    static string ValueOf(string[] lines, string key) =>
        lines.Single(l => l.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..];

    static string[] Replace(string[] lines, string key, string value) => lines
        .Select(l => l.StartsWith(key + "=", StringComparison.Ordinal) ? key + "=" + value : l).ToArray();

    static string[] Drop(string[] lines, string key) =>
        lines.Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal)).ToArray();

    static string[] Twice(string[] lines, string key) => lines
        .SelectMany(l => l.StartsWith(key + "=", StringComparison.Ordinal) ? new[] { l, l } : new[] { l }).ToArray();
}
