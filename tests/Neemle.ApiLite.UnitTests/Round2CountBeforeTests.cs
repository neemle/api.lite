// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-01).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2CountBeforeTests
{
    private const string Permission =
        "!await __tenantAccess.HasPermission(" +
        "global::System.Guid.Parse(__uid), __tenantId, " +
        "\"fixture.compound.manage\")";

    [Fact]
    public void Commented_permission_does_not_count()
    {
        var source =
            "/* if (" + Permission + ") { return; } */\n" +
            "if (" + Permission +
            ".ContinueWith(_ => true)) { return; }";

        Assert.Equal(
            0,
            GeneratedText.CountBefore(
                source, Permission, ")", "||", "&&"));
    }

    [Theory]
    [InlineData("// Check())\n")]
    [InlineData("/* Check()) */")]
    [InlineData("var text = \"Check())\";")]
    [InlineData("var text = @\"Check())\";")]
    [InlineData("var text = \"\"\"Check())\"\"\";")]
    public void Needle_inside_non_code_does_not_count(
        string source)
    {
        Assert.Equal(
            0,
            GeneratedText.CountBefore(
                source, "Check()", ")"));
    }

    [Fact]
    public void Only_the_real_code_occurrence_counts()
    {
        const string source = """
// Check())
var text = "Check())";
if (Check()) { Actual(); }
""";

        Assert.Equal(
            1,
            GeneratedText.CountBefore(
                source, "Check()", ")"));
    }
}
