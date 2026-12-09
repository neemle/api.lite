using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelGateVocabularyTests
{
    private static readonly string[] Ids =
        ["APILITE002", "APILITE004", "APILITE018", "APILITE019", "APILITE020", "APILITE021", "APILITE040"];

    private static readonly string[] Words = ["tenant", "workspace", "scope"];

    private static readonly Microsoft.CodeAnalysis.DiagnosticDescriptor[] Descriptors =
    [
        ApiGenerator.MoreThanOneModelToken, ApiGenerator.InertChildModelGate, ApiGenerator.InertRootModelGate,
        ApiGenerator.BothTenantPredicateAttributes, ApiGenerator.PermissionWithoutModel,
        ApiGenerator.ModelRouteNotAuthenticated,
    ];

    [Fact(DisplayName = "the title and the text of the model gate descriptors name no tenant, workspace or scope")]
    public void The_descriptors_are_neutral()
    {
        foreach (var descriptor in Descriptors)
        {
            var text = descriptor.Title + " " + descriptor.MessageFormat;
            Assert.All(Words, w => Assert.DoesNotContain(w, text, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact(DisplayName = "the seven release rows keep their ids, one row each, in the neutral words")]
    public void The_release_rows_keep_their_ids_and_are_neutral()
    {
        var rows = File
            .ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"))
            .Where(l => Ids.Any(i => l.StartsWith(i + " | ApiLite | Error | ", StringComparison.Ordinal))).ToList();

        Assert.Equal(Ids.Length, rows.Count);
        Assert.Equal(
            ["APILITE002", "APILITE004", "APILITE020", "APILITE021", "APILITE019", "APILITE040"],
            Descriptors.Select(d => d.Id));
        Assert.All(rows, r => Assert.All(Words, w => Assert.DoesNotContain(w, r, StringComparison.OrdinalIgnoreCase)));
    }
}
