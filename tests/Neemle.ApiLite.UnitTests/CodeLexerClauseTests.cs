using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60: the three clauses of the lexer that the rows of CodeLexerSoundnessTests did not pin, each read through a
// literal that ends one way with the clause and another without it: the look-behind of the format colon (a `::` is
// no colon of a format), the four hex digits of \x, and the parentheses around a colon (a conditional's colon is code).
[Trait("Layer", "Unit")]
public sealed class CodeLexerClauseTests
{
    private static void IsOneToken(string literal, CodeToken.Kinds kind)
    {
        var tokens = CodeLexer.Lex("x = " + literal + "; y");

        Assert.Equal(["x", "=", literal, ";", "y"], GeneratedText.Code("x = " + literal + "; y").Select(t => t.Text));
        Assert.Equal(kind, Assert.Single(tokens, t => t.Text == literal).Kind);
    }

    [Theory(DisplayName = "the second colon of a `::` in a hole is no format colon: a closing brace in a string after "
                          + "it ends nothing")]
    [InlineData("$\"{global::F(\"}\")}\"")]
    [InlineData("$\"{a::B(\"}\")}\"")]
    public void The_second_colon_of_a_double_colon_is_not_a_format(string literal) =>
        IsOneToken(literal, CodeToken.Kinds.String);

    [Theory(DisplayName = "a char literal with four hex digits after \\x is one Char token")]
    [InlineData("'\\x1234'")]
    [InlineData("'\\xFFFF'")]
    [InlineData("'\\x0041'")]
    public void A_char_with_four_hex_digits_after_x_is_one_token(string literal) =>
        IsOneToken(literal, CodeToken.Kinds.Char);

    [Theory(DisplayName = "a colon inside parentheses or brackets in a hole is code: a closing brace in a string after "
                          + "it ends nothing")]
    [InlineData("$\"{(a ? 1 : \"}\")}\"")]
    [InlineData("$\"{F(a ? 1 : \"}\")}\"")]
    [InlineData("$\"{xs[a ? 1 : 2] + \"}\"}\"")]
    public void A_colon_inside_parentheses_is_not_a_format(string literal) =>
        IsOneToken(literal, CodeToken.Kinds.String);
}
