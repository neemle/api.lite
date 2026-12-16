using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DiagnosticWordingTests
{
    private const string DenialHost = "public void AuditDenial(object token, Guid orgId, string entity) { }";

    private static IEnumerable<DiagnosticDescriptor> Descriptors() =>
        typeof(ApiGenerator).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
            .Select(f => (DiagnosticDescriptor)f.GetValue(null)!)
            .Distinct();

    [Fact(DisplayName = "[APIL-185 AC1] no diagnostic of the generator carries either word in its id, title, message "
        + "or description")]
    public void No_descriptor_names_either_word()
    {
        var descriptors = Descriptors().ToArray();

        Assert.True(descriptors.Length > 50, descriptors.Length.ToString());
        Assert.Empty(descriptors.SelectMany(d => new[]
            {
                d.Id, d.Title.ToString(), d.MessageFormat.ToString(), d.Description.ToString(),
            }
            .SelectMany(text => VocabularyAudit.InText(text).Select(hit => d.Id + ":" + hit))));
    }

    [Fact(DisplayName = "[APIL-185 AC1] a denial hook that declares no row is refused in words that name a model, not "
        + "a tenant")]
    public void The_denial_row_refusal_names_a_model()
    {
        var named = Named(Parse("AuditDenial = \"thing read\", DenialArg = \"id\""));
        var source = NoModel(Source(named, "Guid id", "Neemle.ApiLite.Outcome<Thing>", host: DenialHost));

        var reported = Assert.Single(Run(source));

        Assert.Equal("APILITE015", reported.Id);
        Assert.Contains("carries no [McpDenialRows]", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("which model it is filed against", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Empty(VocabularyAudit.InText(reported.GetMessage()));
    }

    [Theory(DisplayName = "[APIL-185 AC1] the refusals that named a tenant name the denial's id argument")]
    [InlineData("AuditDenial = \"thing read\"", "AuditDenial is declared but DenialArg is not")]
    [InlineData("AuditDenial = \"thing read\", DenialArg = \"nothing\"", "DenialArg names 'nothing'")]
    [InlineData("AuditDenial = \"thing read\", DenialArg = \"title\"", "DenialArg names 'title'")]
    public void The_denial_argument_refusals_name_no_tenant(string named, string sentence)
    {
        var source = NoModel(Source(
            Named(Parse(named)), "Guid id, string? title", "Neemle.ApiLite.Outcome<Thing>",
            host: "[McpDenialRows(\"thing\")] " + DenialHost));

        var reported = Assert.Single(Run(source));

        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
        Assert.Empty(VocabularyAudit.InText(reported.GetMessage()));
    }
}
