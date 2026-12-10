using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC5: the new surface (the attribute, its reader, the emission, its rows of the release notes and of the
// diagnostics page, and the new tests but the Legacy goldens, which hold the text of Legacy wrappers) names neither of
// the two words the declaration channel keeps out.
[Trait("Layer", "Unit")]
public sealed class WriteAuditSurfaceTests
{
    private static readonly string[] Banned = ["ten" + "ant", "work" + "space"];

    [Fact(DisplayName = "no file of the write-audit surface and no row of it names a forbidden word")]
    public void The_surface_names_no_forbidden_word()
    {
        var generator = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");
        var files = new List<string>
        {
            LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Declarations", "ApiLiteWriteAuditAttribute.cs"),
            LibraryTree.Path("src", "Neemle.ApiLite.Generator", "McpToolGenerator.Audit.cs"),
        };
        files.AddRange(Directory.GetFiles(Path.Combine(generator, "Declarations"), "WriteAudit*.cs"));
        files.AddRange(Directory.GetFiles(
            Path.Combine(LibraryTree.Root, "tests", "Neemle.ApiLite.UnitTests", "ModelAudit"), "*.cs")
            .Where(f => !f.EndsWith("WriteAuditLegacyGoldenTests.cs", StringComparison.Ordinal)));
        var rows = File.ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"))
            .Concat(File.ReadAllLines(LibraryTree.Path("docs", "diagnostics.md")))
            .Where(l => l.Contains("APILITE061", StringComparison.Ordinal));

        var texts = files.Select(File.ReadAllText).Concat(rows).ToList();

        Assert.True(files.Count >= 12, "the surface holds " + files.Count + " files");
        Assert.Equal(2, rows.Count());
        Assert.All(texts, t => Assert.DoesNotContain(
            Banned, b => t.Contains(b, StringComparison.OrdinalIgnoreCase)));
    }
}
