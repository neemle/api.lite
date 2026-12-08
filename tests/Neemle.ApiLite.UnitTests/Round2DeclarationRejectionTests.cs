// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-20).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2DeclarationRejectionTests
{
    [Theory]
    [InlineData("M<int>(x);")]
    [InlineData("var y = M<int>(x) { };")]
    [InlineData("var y = new M<int>(x) { };")]
    [InlineData("if (M < N) { Actual(); }")]
    [InlineData("void M<T(")]
    [InlineData("void M<T")]
    public void No_declaration_means_no_declaration_record(
        string text)
    {
        Assert.Empty(
            GeneratedText.Declarations(
                text, "M", exact: true));
    }

    [Fact]
    public void A_real_empty_method_still_has_a_declaration()
    {
        var declaration = Assert.Single(
            GeneratedText.Declarations(
                "void M(int value) { }",
                "M",
                exact: true));

        Assert.NotEmpty(declaration.Parameters);
        Assert.Empty(declaration.Body);
    }
}
