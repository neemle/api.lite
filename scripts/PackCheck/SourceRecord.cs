using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;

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

    // The SHA-256 (hexadecimal) and the SHA-512 (base 64, as nuget.org shows it) of the nupkg the record describes.
    internal void ExpectDigests(byte[] nupkg, List<string> failures)
    {
        Expect("sha256", Convert.ToHexStringLower(SHA256.HashData(nupkg)), "the package is", failures);
        Expect("sha512", Convert.ToBase64String(SHA512.HashData(nupkg)), "the package is", failures);
    }

    // The commit line must be one commit of 40 lowercase hexadecimal digits and the one the package's nuspec names
    // in its <repository> element (`named`, null when it names none).
    internal void ExpectCommit(string? named, List<string> failures)
    {
        var found = _lines["commit"].ToList();
        if (found.Count == 1 && found[0].Length == 40 && found[0].All(char.IsAsciiHexDigitLower))
            Expect("commit", named ?? "(none)", "the package's nuspec names", failures);
        else
            failures.Add($"{_code} {_path} records commit {Shown(found)}, "
                + "expected one commit of 40 lowercase hexadecimal digits");
    }

    static string Shown(List<string> found) => found.Count == 0 ? "(none)" : string.Join(" and ", found);
}

// What a nupkg's nuspec says about itself, for the checks of a record.
internal static class Nuspec
{
    internal static XElement Root(byte[] nupkg)
    {
        using var zip = new ZipArchive(new MemoryStream(nupkg), ZipArchiveMode.Read);
        var entry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream).Root!;
    }

    // The commit of <repository commit="..."/>, null when the nuspec names none.
    internal static string? RepositoryCommit(byte[] nupkg) => Root(nupkg).Descendants()
        .FirstOrDefault(e => e.Name.LocalName == "repository")?.Attribute("commit")?.Value;
}
