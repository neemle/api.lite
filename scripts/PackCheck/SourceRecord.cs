namespace PackCheck;

// The provenance record that sits beside a package (nuget-local/<id>.source): one key=value per line, written when the
// package was taken. A record is checked against the package it describes, one line at a time. A line that is absent,
// written twice or different is refused with the record's code, its path and the line's key, so a planted record
// shows which line the check caught (SourceRecordPlants).
internal sealed class SourceRecord
{
    readonly string _code;
    readonly string _path;
    readonly ILookup<string, string> _lines;

    internal SourceRecord(string code, string path, IEnumerable<string> lines)
    {
        _code = code;
        _path = path;
        _lines = lines
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToLookup(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
    }

    internal static string[] ReadLines(string path) => File.Exists(path) ? File.ReadAllLines(path) : [];

    // The line `key` must be there exactly once and equal `expected`; `what` says where `expected` comes from.
    internal void Expect(string key, string expected, string what, List<string> failures)
    {
        var found = _lines[key].ToList();
        if (found.Count == 1 && found[0] == expected) return;
        failures.Add($"{_code} {_path} records {key} {Shown(found)}, {what} {expected}");
    }

    static string Shown(List<string> found) => found.Count == 0 ? "(none)" : string.Join(" and ", found);
}
