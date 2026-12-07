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

    // The commit of <repository commit="..."/>, null when the nuspec names none.
    internal static string? RepositoryCommit(byte[] nupkg) => Root(nupkg).Descendants()
        .FirstOrDefault(e => e.Name.LocalName == "repository")?.Attribute("commit")?.Value;
}
