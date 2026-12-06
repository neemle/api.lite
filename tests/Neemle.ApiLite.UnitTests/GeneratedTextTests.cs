using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (TL 803): GeneratedText.Compact removes layout, and only layout. Strings of every kind, char literals and
// comments are carried through untouched, so a test that pinned a literal still pins it byte for byte.
[Trait("Layer", "Unit")]
public sealed class GeneratedTextTests
{
    [Theory(DisplayName = "texts that differ only in layout around punctuation compare equal")]
    [InlineData("F(a, b)", "F(a,b)")]
    [InlineData("F(\n    a,\n    b)", "F(a, b)")]
    [InlineData("F( a )", "F(a)")]
    [InlineData("x is { } y", "x is {} y")]
    [InlineData("G<\n    T>(a)", "G<T>(a)")]
    [InlineData("a ? b : c", "a?b:c")]
    [InlineData("F(\"a, b\",\n  c)", "F(\"a, b\", c)")]
    [InlineData("var s = @\"x\ny\"; F(\n a)", "var s = @\"x\ny\"; F(a)")]
    [InlineData("F('(', a )", "F('(',a)")]
    [InlineData("a; // keep  this\nb", "a;// keep  this\nb")]
    [InlineData("a  b\n\tc", "a b c")]
    public void Layout_alone_is_not_a_difference(string left, string right) =>
        Assert.Equal(GeneratedText.Compact(left), GeneratedText.Compact(right));

    [Theory(DisplayName = "texts that differ inside a string or a comment never compare equal")]
    [InlineData("F(\"a, b\")", "F(\"a,b\")")]
    [InlineData("F(\"x : y\")", "F(\"x:y\")")]
    [InlineData("F(\"a ( b\")", "F(\"a(b\")")]
    [InlineData("F(\"a  b\")", "F(\"a b\")")]
    [InlineData("F(\"a\\\", b\")", "F(\"a\\\",b\")")]
    [InlineData("F(@\"a, b\")", "F(@\"a,b\")")]
    [InlineData("F($\"{a}, b\")", "F($\"{a},b\")")]
    [InlineData("F(@$\"{a} ; b\")", "F(@$\"{a};b\")")]
    [InlineData("F(\"\"\"a, b\"\"\")", "F(\"\"\"a,b\"\"\")")]
    [InlineData("F(\"\"\"\"x \" , y\"\"\"\")", "F(\"\"\"\"x \",y\"\"\"\")")]
    [InlineData("a; // one , two\nb", "a; // one,two\nb")]
    [InlineData("a; /* x : y */ b", "a; /* x:y */ b")]
    [InlineData("a; // one\nb", "a; // two\nb")]
    public void A_literal_or_a_comment_is_carried_through_untouched(string left, string right) =>
        Assert.NotEqual(GeneratedText.Compact(left), GeneratedText.Compact(right));

    [Theory(DisplayName = "the text of a literal or a comment is returned exactly as written")]
    [InlineData("F(\"a ,  b\" , c)", "F(\"a ,  b\",c)")]
    [InlineData("F(@\"a ,\n b\" , c)", "F(@\"a ,\n b\",c)")]
    [InlineData("F('(' , c)", "F('(',c)")]
    [InlineData("a ; // x ,  y", "a;// x ,  y")]
    [InlineData("a ; /* x ,  y */ b", "a;/* x ,  y */ b")]
    public void The_literal_survives_byte_for_byte(string input, string expected) =>
        Assert.Equal(expected, GeneratedText.Compact(input));

    [Fact(DisplayName = "a fragment that cuts a string open is compared as code")]
    public void An_unclosed_string_is_not_lifted() =>
        Assert.Equal(GeneratedText.Compact("F(\"a, b"), GeneratedText.Compact("F(\"a,b"));
}
