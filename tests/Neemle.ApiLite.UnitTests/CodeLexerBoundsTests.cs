using System.Diagnostics;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (section 803, QA findings F1 to F3): the lexer reads hostile text in time and stack that follow its length,
// and it knows every line end the language knows.
[Trait("Layer", "Unit")]
public sealed class CodeLexerBoundsTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    private static string Joined(List<CodeToken> tokens) => string.Concat(tokens.Select(t => t.Text));

    [Theory(DisplayName = "a long run of $ or @ is lexed in linear time and carried through byte for byte")]
    [InlineData("$")]
    [InlineData("@")]
    [InlineData("$@")]
    public void A_long_run_of_prefix_characters_is_linear(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 100_000));
        var watch = Stopwatch.StartNew();

        var tokens = CodeLexer.Lex(text);

        Assert.True(watch.Elapsed < Bound, $"{text.Length} characters took {watch.Elapsed}");
        Assert.Equal(text, Joined(tokens));
        Assert.DoesNotContain(tokens, t => t.Kind is CodeToken.Kinds.String or CodeToken.Kinds.Malformed);
    }

    [Fact(DisplayName = "a run of prefix characters starts a literal only through its last one or two characters")]
    public void A_literal_prefix_is_at_most_two_characters()
    {
        var four = CodeLexer.Lex("$@$@\"a\"");
        var five = CodeLexer.Lex("$@$@$\"a\"");

        Assert.Equal([("$", CodeToken.Kinds.Punct), ("@", CodeToken.Kinds.Punct), ("$@\"a\"", CodeToken.Kinds.String)],
            Pairs(four));
        Assert.Equal(
            [("$", CodeToken.Kinds.Punct), ("@", CodeToken.Kinds.Punct), ("$", CodeToken.Kinds.Punct),
             ("@$\"a\"", CodeToken.Kinds.String)], Pairs(five));
    }

    [Theory(DisplayName = "a long run of $ before a quote or three quotes is lexed in linear time")]
    [InlineData("\"a\"", 100_000)]
    [InlineData("\"\"\"a\"\"\"", 1)]
    public void A_long_run_before_a_literal_is_linear(string literal, int tokens)
    {
        var text = new string('$', 100_000) + literal;
        var watch = Stopwatch.StartNew();

        var lexed = CodeLexer.Lex(text);

        Assert.True(watch.Elapsed < Bound, $"{text.Length} characters took {watch.Elapsed}");
        Assert.Equal(tokens, lexed.Count);
        Assert.Equal(text, Joined(lexed));
        Assert.Equal(CodeToken.Kinds.String, lexed[^1].Kind);
    }

    [Theory(DisplayName = "a run of closing braces narrower than a raw hole's width is read once, in the body and in "
                          + "the format: linear time")]
    [InlineData("")]
    [InlineData(":")]
    public void A_narrow_closing_run_is_read_once(string format)
    {
        var text = new string('$', 100_001) + "\"\"\"" + new string('{', 100_001) + "x" + format
            + new string('}', 100_000);
        var watch = Stopwatch.StartNew();

        var tokens = CodeLexer.Lex(text);

        Assert.True(watch.Elapsed < Bound, $"{text.Length} characters took {watch.Elapsed}");
        Assert.Equal(text, Joined(tokens));
        Assert.Equal(CodeToken.Kinds.Malformed, tokens[^1].Kind);
    }

    private static string Nested(int depth) =>
        "x = " + string.Concat(Enumerable.Repeat("$\"{", depth)) + "1" + string.Concat(Enumerable.Repeat("}\"", depth));

    [Fact(DisplayName = "strings nested in holes to a sane depth are one string token")]
    public void Nested_holes_to_a_sane_depth_are_one_literal()
    {
        var text = Nested(20);

        var tokens = CodeLexer.Lex(text);

        Assert.Equal(text, Joined(tokens));
        Assert.Equal(CodeToken.Kinds.String, tokens[^1].Kind);
        Assert.StartsWith("$\"{", tokens[^1].Text);
        Assert.EndsWith("}\"", tokens[^1].Text);
    }

    [Theory(DisplayName = "holes nested without limit are a literal that never ends, refused without a stack overflow")]
    [InlineData("$\"{")]
    [InlineData("$@\"{")]
    [InlineData("$$\"\"\"{{")]
    public void Unbounded_nesting_is_a_malformed_literal(string unit)
    {
        var text = "x = " + string.Concat(Enumerable.Repeat(unit, 50_000));

        var tokens = CodeLexer.Lex(text);

        Assert.Equal(text, Joined(tokens));
        Assert.Equal(CodeToken.Kinds.Malformed, tokens[^1].Kind);
        Assert.Equal(text.Length - 4, tokens[^1].Text.Length);
    }

    [Fact(DisplayName = "a well-formed literal nested deeper than the limit is refused whole, one below it is not")]
    public void The_nesting_limit_is_one_edge()
    {
        var within = CodeLexer.Lex(Nested(33));
        var beyond = CodeLexer.Lex(Nested(34));

        Assert.Equal(CodeToken.Kinds.String, within[^1].Kind);
        Assert.Equal(CodeToken.Kinds.Malformed, beyond[^1].Kind);
        Assert.Equal(Nested(34), Joined(beyond));
    }

    [Theory(DisplayName = "U+0085, U+2028 and U+2029 end a line: a comment, a directive, a string and a char")]
    [InlineData('\u0085')]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    public void Unicode_line_ends_are_line_ends(char end)
    {
        var comment = CodeLexer.Lex("// c" + end + "x");
        var directive = CodeLexer.Lex("a" + end + "#if X" + end + "b");
        var text = CodeLexer.Lex("\"a" + end + "b\"");
        var character = CodeLexer.Lex("'" + end + "'");

        Assert.Equal([("// c" + end, CodeToken.Kinds.Comment), ("x", CodeToken.Kinds.Word)], Pairs(comment));
        Assert.Equal(
            [("a", CodeToken.Kinds.Word), (end.ToString(), CodeToken.Kinds.Space),
             ("#if X" + end, CodeToken.Kinds.Directive), ("b", CodeToken.Kinds.Word)], Pairs(directive));
        Assert.Equal(CodeToken.Kinds.Malformed, text[0].Kind);
        Assert.DoesNotContain(character, t => t.Kind == CodeToken.Kinds.Char);
    }

    private static (string, CodeToken.Kinds)[] Pairs(List<CodeToken> tokens) =>
        [.. tokens.Select(t => (t.Text, t.Kind))];
}
