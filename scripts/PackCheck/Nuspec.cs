using System.IO.Compression;
using System.Xml.Linq;

namespace PackCheck;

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

    // The id and the version in the nuspec of the package are the ones the record is about: a record whose digests are
    // those of another package still describes it. Adds one failure for each that differs.
    internal static void ExpectIdentity(
        byte[] nupkg, string id, string version, SourceRecord record, List<string> failures)
    {
        var root = Root(nupkg);
        foreach (var (name, expected) in new[] { ("id", id), ("version", version) })
        {
            var actual = Value(root, name);
            if (actual != expected)
                record.Refuse($"the package's nuspec says {name} {actual ?? "(none)"}, expected {expected}", failures);
        }
    }

    // The text of the first element of that local name, null when there is none.
    internal static string? Value(XElement root, string name) =>
        root.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    // The commit of <repository commit="..."/>, null when the nuspec names none.
    internal static string? RepositoryCommit(byte[] nupkg) => Root(nupkg).Descendants()
        .FirstOrDefault(e => e.Name.LocalName == "repository")?.Attribute("commit")?.Value;
}
