using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA F2 of ebe6ba9): GeneratedText pairs a `<` with the `>` that closes its generic list in one pass, and a
// `;`, `{`, `}`, `(` or `)` between them ends every list still open: no generic list holds one of them, so the `<` in
// front of it is a comparison and the `>` after it a comparison or a shift. Nothing pinned that clear: a pairing that
// kept the openers across such a token passed every test, and read `x < a; b > (c) { d }` as a generic method `x`.
[Trait("Layer", "Unit")]
public sealed class GeneratedTextGenericEndsTests
{
    [Theory(DisplayName = "a terminator between a less-than sign and a greater-than sign ends the generic list")]
    [InlineData("x < a; b > (c) { d }")]
    [InlineData("x < a { b > (c) { d }")]
    [InlineData("x < a } b > (c) { d }")]
    [InlineData("x < a ( b > (c) { d }")]
    [InlineData("x < a ) b > (c) { d }")]
    public void A_terminator_ends_the_generic_list_that_is_open(string text)
    {
        Assert.Empty(GeneratedText.Declared(text, "x").Body);
        Assert.Empty(GeneratedText.Declared(text, "x").Parameters);
        Assert.DoesNotContain(GeneratedText.Code(text).FindIndex(t => t.Text == "x"),
            GeneratedText.DeclaredNames(GeneratedText.Code(text)));
    }

    [Theory(DisplayName = "a generic list that holds no terminator is one, whatever else stands around it")]
    [InlineData("x < a, b > (c) { d }")]
    [InlineData("x < a < b > > (c) { d }")]
    [InlineData("a; x < a, b > (c) { d }")]
    [InlineData("a { } x < a, b > (c) { d }")]
    public void A_generic_list_without_a_terminator_is_a_generic_list(string text)
    {
        var (parameters, body) = GeneratedText.Declared(text, "x");

        Assert.Equal(["c"], parameters.Select(t => t.Text));
        Assert.Equal(["d"], body.Select(t => t.Text));
        Assert.Contains(GeneratedText.Code(text).FindIndex(t => t.Text == "x"),
            GeneratedText.DeclaredNames(GeneratedText.Code(text)));
    }
}
