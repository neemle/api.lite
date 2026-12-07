using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace PackCheck;

// What a nupkg's nuspec says about itself, for the checks of a record. The package is read to a failure and never to an
// exception: an archive that is no zip, one that holds no nuspec or two, or a nuspec that is no XML is a failure of the
// record that names the package, with the record's code. A record opens the archive only after its digests held: the
// bytes that failed them are not the package the record describes.
internal static class Nuspec
{
    // The root of the one nuspec of the package; null, with the reason, when there is not exactly one that reads.
    internal static (XElement? Root, string? Fault) Read(byte[] nupkg)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(nupkg), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).ToList();
            if (entries.Count != 1) return (null, $"holds {entries.Count} nuspec entries, expected exactly one");
            using var stream = entries[0].Open();
            return (XDocument.Load(stream).Root, null);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException)
        {
            return (null, "cannot be read: " + e.Message);
        }
    }

    // The nuspec of the package after what every record owes it: it reads, and its id and version are the ones the
    // record is about (a record whose digests are those of another package still describes it). Adds one failure for
    // each that is not so; null when the nuspec did not read.
    internal static XElement? Checked(
        SourceRecord record, string id, string version, byte[] nupkg, List<string> failures)
    {
        var (root, fault) = Read(nupkg);
        if (root is null)
        {
            record.Refuse($"the package {fault}", failures);
            return null;
        }

        foreach (var (name, expected) in new[] { ("id", id), ("version", version) })
        {
            var actual = Value(root, name);
            if (actual != expected)
                record.Refuse($"the package's nuspec says {name} {actual ?? "(none)"}, expected {expected}", failures);
        }

        return root;
    }

    // The text of the first element of that local name, null when there is none.
    internal static string? Value(XElement root, string name) =>
        root.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    // The commit of <repository commit="..."/>, null when the nuspec names none.
    internal static string? RepositoryCommit(XElement root) => root.Descendants()
        .FirstOrDefault(e => e.Name.LocalName == "repository")?.Attribute("commit")?.Value;
}
