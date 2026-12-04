using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-47: docs/peer-generators.md is the general contract for any generator that works with the ApiLite generators,
// so it names no product, application or library other than the three this repository is made of, and what it says of
// the manifest and the diagnostic is the text the code carries.
[Trait("Layer", "Unit")]
public sealed partial class PeerGeneratorsPageTests
{
    private static readonly string[] Allowed = ["Neemle.ApiLite", "Neemle.JsonLite", "Neemle.CSharpComposer"];

    // Names a page about peers could be tempted to use as the example: other products of the same family, mappers,
    // ORMs, serializers, documentation generators, the compiler's own package and the test framework.
    private static readonly string[] Foreign =
    [
        "Neemle.MiniApi", "Neemle.Orm", "Neemle.SystemTextJson", "Microsoft.CodeAnalysis", "Roslyn", "EntityFramework",
        "Entity Framework", "Dapper", "Npgsql", "Mapperly", "AutoMapper", "Newtonsoft", "Json.NET", "protobuf",
        "MessagePack", "Swashbuckle", "NSwag", "MediatR", "xunit", "System.Text.Json", "json.lite",
    ];

    private static string Page => File.ReadAllText(LibraryTree.Path("docs", "peer-generators.md"));

    [GeneratedRegex(@"Neemle\.[A-Za-z0-9]+")]
    private static partial Regex NeemleName();

    [Fact(DisplayName = "the page names no Neemle package but Neemle.ApiLite, Neemle.JsonLite and "
        + "Neemle.CSharpComposer, and none of the known library names")]
    public void The_page_names_no_foreign_product()
    {
        var page = Page;

        var neemle = NeemleName().Matches(page).Select(m => m.Value).Distinct().ToArray();
        Assert.Empty(neemle.Where(n => !Allowed.Contains(n)));
        Assert.Contains("Neemle.ApiLite", neemle);
        Assert.Contains("Neemle.JsonLite", neemle);

        Assert.Empty(Foreign.Where(f => page.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact(DisplayName = "the scan is not vacuous: a page that names a foreign library or product, or a longer "
        + "name that begins with an allowed one, is refused")]
    public void The_scan_refuses_a_foreign_name()
    {
        var spoiled = Page + "\nThe peer is Neemle.Orm, or Mapperly, or Neemle.ApiLite2.\n";

        var foreign = NeemleName().Matches(spoiled).Select(m => m.Value).Where(n => !Allowed.Contains(n)).ToArray();
        Assert.Contains("Neemle.Orm", foreign);
        Assert.Contains("Neemle.ApiLite2", foreign);
        Assert.NotEmpty(Foreign.Where(f => spoiled.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact(DisplayName = "the page quotes the manifest keys, the file and the diagnostic id the code uses")]
    public void The_page_quotes_what_the_code_carries()
    {
        var page = Page;

        Assert.Contains(SeenMembers.Prefix + "<metadata name>", page, StringComparison.Ordinal);
        Assert.Contains(SeenMembers.IgnoreKey, page, StringComparison.Ordinal);
        Assert.Contains(SeenMembersGenerator.HintName, page, StringComparison.Ordinal);
        Assert.Contains(PeerAddedMemberAnalyzer.Id, page, StringComparison.Ordinal);
        Assert.Contains("docs/peer-generators.md", PeerAddedMemberAnalyzer.PeerAddedMember.MessageFormat.ToString(),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the docs index links the page, and its prose lines stay within 120 characters")]
    public void The_index_links_the_page_and_the_lines_are_short()
    {
        var index = File.ReadAllText(LibraryTree.Path("docs", "README.md"));
        Assert.Contains("(peer-generators.md)", index, StringComparison.Ordinal);

        var tooLong = Page.Split('\n')
            .Where(l => l.Length > 120 && !l.TrimStart().StartsWith('|'))
            .ToArray();
        Assert.Empty(tooLong);
    }
}
