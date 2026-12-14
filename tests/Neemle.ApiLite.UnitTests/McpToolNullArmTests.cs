using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the arms of McpToolGenerator that read a declaration the compiler would not let a
// careful author write but a lookalike, a null constant or a half-typed attribute does reach. Every row is the accepted
// baseline of McpToolFixture with ONE value an attribute can carry and the generator must still answer with a refusal
// (never an exception): a null element of a string[] named argument, a null Mask, a parameterless attribute, a host
// whose metadata name does not resolve, a dotted slot of a parameter that is not a shape.
[Trait("Layer", "Unit")]
public sealed class McpToolNullArmTests
{
    private const string Denial = "[McpDenialRows(\"thing\")] ";
    private const string DenialMember = "public void AuditDenial(object token, Guid tenantId, string entity) { }";
    private const string NullEntry = " = new string[] { null }";

    // (label, named arguments, parameters, host members, expected sentence)
    public static TheoryData<string, string, string, string, string> Null_rows => new()
    {
        { "a null Mask", "Mask = (string?)null", "Guid id", "", "no Mask literal" },
        { "a null published refusal", "PublishedRefusals" + NullEntry, "Guid id", "",
            "declares an entry with no wording" },
        { "a null Arguments entry", "Arguments" + NullEntry, "Guid id", "",
            "is not '<parameter> = <alias> | <alias>'" },
        { "a null AliasHints entry", "AliasHints" + NullEntry, "Guid id", "",
            "is not '<argument> = <published hint>'" },
        { "a null Required entry", "Required" + NullEntry, "Guid id", "", "an entry with no argument name" },
        { "a null RequiredGroups entry", "RequiredGroups" + NullEntry, "Guid id", "", "names 0 spelling(s)" },
        { "a null Malformed entry", "Malformed" + NullEntry, "Guid id", "",
            "is not '<parameter> = <refusal literal>'" },
        { "a null DenialFacts entry",
            "AuditDenial = \"thing read\", DenialTenant = \"id\", DenialFacts" + NullEntry, "Guid id",
            Denial + DenialMember, "is not '<metadata key> = <parameter>'" },
        { "a Malformed slot dotted under a parameter that is no shape", "Malformed = new[] { \"id.sub = bad\" }",
            "Guid id", "", "no binding in this wrapper can ever return" },
    };

    [Theory(DisplayName = "a null where an attribute names a string is read as no text and refused, never thrown on")]
    [MemberData(nameof(Null_rows))]
    public void A_null_constant_is_refused_with_the_sentence_of_an_empty_one(
        string label, string overrides, string parameters, string host, string sentence)
    {
        var reported = Assert.Single(Run(NoModel(Source(Named(Parse(overrides)), parameters, host: host))));
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }

    [Fact(DisplayName = "a tool name that is the null constant is read as empty and refused")]
    public void A_null_tool_name_is_an_empty_one()
    {
        var source = NoModel(Source(Named()))
            .Replace("[McpTool(\"thing.read\"", "[McpTool((string?)null", StringComparison.Ordinal);
        var reported = Assert.Single(Run(source));
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains("the tool name is empty", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an attribute that offers no constructor argument carries no tool name, which is refused")]
    public void A_tool_attribute_with_no_name_is_refused()
    {
        var source = NoModel(Source(Named()))
            .Replace("[McpTool(\"thing.read\",", "[McpTool(", StringComparison.Ordinal)
            .Replace(
                "public McpToolAttribute(string tool) { Tool = tool; }",
                "public McpToolAttribute() { Tool = \"\"; }", StringComparison.Ordinal);
        var reported = Assert.Single(Run(source));
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains("the tool name is empty", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host whose display name is no metadata name emits nothing and reports nothing")]
    public void A_generic_host_is_not_resolved_and_stays_silent()
    {
        var source = NoModel(Source(Named())).Replace(
            "partial class FixtureHost", "partial class FixtureHost<TWire>", StringComparison.Ordinal);
        Assert.Empty(Run(source));
    }
}
