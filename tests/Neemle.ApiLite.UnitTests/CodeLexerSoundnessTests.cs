using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (section 803 round 3, L01 to L12): what the lexer takes for one token, and what it leaves as code. Each row
// is read through the code tokens that FOLLOW the literal as well, so a literal that ended early or late shows in the
// tokens after it and not only in its own text.
[Trait("Layer", "Unit")]
public sealed class CodeLexerSoundnessTests
{
    private static string[] CodeTexts(string text) => [.. GeneratedText.Code(text).Select(t => t.Text)];

    private static void IsOneLiteral(string literal)
    {
        var tokens = CodeLexer.Lex("x = " + literal + "; y");

        Assert.Equal(["x", "=", literal, ";", "y"], CodeTexts("x = " + literal + "; y"));
        Assert.Equal(CodeToken.Kinds.String, Assert.Single(tokens, t => t.Text == literal).Kind);
    }

    [Theory(DisplayName = "a comment inside an interpolation hole hides the quote, the brace and the colon it holds")]
    [InlineData("$\"{a /* \" } : */ + b}\"")]
    [InlineData("$\"{a // \" }\n}\"")]
    [InlineData("$@\"{a /* \" } */}\"")]
    [InlineData("$$\"\"\"{{a /* }} \"\"\" */}}\"\"\"")]
    public void A_comment_in_a_hole_is_part_of_the_string(string literal) => IsOneLiteral(literal);

    [Theory(DisplayName = "a brace of the code inside a raw interpolation hole is not its end, even beside the "
                          + "closing braces")]
    [InlineData("$$\"\"\"{{ new { A = 1 } }}\"\"\"")]
    [InlineData("$$\"\"\"{{ new { A = 1 }}}\"\"\"")]
    [InlineData("$$\"\"\"{{ F(new { A = new { B = 2 } }) }} } \"\"\"")]
    [InlineData("$$\"\"\"{{ x }} {{{ y }}} \"\"\"")]
    [InlineData("$$\"\"\"{{ F(new { A = new { B = 1 }}, \"\"\"x\"\"\") }}\"\"\"")]
    [InlineData("$$$\"\"\"{{{ G(new { A = new { B = 1 }}}, \"\"\"x\"\"\") }}}\"\"\"")]
    public void A_brace_of_the_code_is_not_the_end_of_a_raw_hole(string literal) => IsOneLiteral(literal);

    [Theory(DisplayName = "a raw interpolated string with five or more dollars is one token")]
    [InlineData("$$$$$\"\"\"a {{{{{ x }}}}} b\"\"\"")]
    [InlineData("$$$$$$\"\"\"{{{{{{ \"a\" }}}}}}\"\"\"")]
    [InlineData("$$$$$\"\"\"{{{{ not a hole \"\"\"")]
    public void A_raw_string_takes_any_number_of_dollars(string literal) => IsOneLiteral(literal);

    [Theory(DisplayName = "a format specifier is text to the end of the hole: its colon, parentheses and comment "
                          + "marks are no code")]
    [InlineData("$\"{x:HH:mm}\"")]
    [InlineData("$\"{x:/*} y\"")]
    [InlineData("$\"{x,10:N2} {y}\"")]
    [InlineData("$\"{(a ? \"}\" : \"{\")}\"")]
    [InlineData("$$\"\"\"{{x:HH:mm}}\"\"\"")]
    public void A_format_specifier_is_not_code(string literal) => IsOneLiteral(literal);

    [Theory(DisplayName = "a char literal that never ends is Malformed through the end of the text, not code")]
    [InlineData("'a")]
    [InlineData("'ab'")]
    [InlineData("'\\n")]
    [InlineData("'\\")]
    public void An_unterminated_char_is_malformed(string literal)
    {
        var tokens = CodeLexer.Lex("x = " + literal + "; y");

        Assert.Equal(CodeToken.Kinds.Malformed, tokens[^1].Kind);
        Assert.Equal(literal + "; y", tokens[^1].Text);
        Assert.Equal(["x", "="], CodeTexts("x = " + literal + "; y"));
    }

    [Theory(DisplayName = "a char literal that ends is one Char token")]
    [InlineData("'a'")]
    [InlineData("'\"'")]
    [InlineData("'\\''")]
    [InlineData("'\\\\'")]
    [InlineData("'\\u0041'")]
    [InlineData("'\\U00000041'")]
    [InlineData("'\\x41'")]
    [InlineData("'\\x4'")]
    [InlineData("'\\n'")]
    [InlineData("'\\0'")]
    public void A_char_is_one_token(string literal)
    {
        var tokens = CodeLexer.Lex("x = " + literal + "; y");

        Assert.Equal(CodeToken.Kinds.Char, Assert.Single(tokens, t => t.Text == literal).Kind);
        Assert.Equal(["x", "=", literal, ";", "y"], CodeTexts("x = " + literal + "; y"));
    }

    [Fact(DisplayName = "a point and a digit with white space between them are two tokens and stay apart in Compact")]
    public void A_separated_point_and_digit_do_not_become_a_number()
    {
        Assert.Equal("x. 5", GeneratedText.Compact("x . 5"));
        Assert.NotEqual(GeneratedText.Compact("x. 5"), GeneratedText.Compact("x.5"));
        Assert.Equal(["x", ".", "5"], CodeTexts("x. 5"));
        Assert.Equal(".5", Assert.Single(CodeLexer.Lex(".5")).Text);
    }

    [Theory(DisplayName = "a number with a suffix, a fraction, an exponent sign or digit separators is one token")]
    [InlineData("1e+5")]
    [InlineData("1E-5")]
    [InlineData("1.5f")]
    [InlineData(".5e-3")]
    [InlineData("0x1F")]
    [InlineData("1_000")]
    [InlineData("10u")]
    [InlineData("1.5m")]
    [InlineData("0b101")]
    public void A_number_is_one_token(string number)
    {
        var token = Assert.Single(CodeLexer.Lex(number));

        Assert.Equal(CodeToken.Kinds.Word, token.Kind);
        Assert.Equal(number, token.Text);
    }

    [Fact(DisplayName = "the E of a hexadecimal number is a digit, so a sign after it is an operator")]
    public void A_hexadecimal_number_takes_no_exponent_sign() =>
        Assert.Equal(["0x1E", "+", "5"], CodeTexts("0x1E+5"));

    [Fact(DisplayName = "a directive stays on a line of its own in Compact, whatever white space stood around it")]
    public void A_directive_keeps_its_own_line()
    {
        var compact = GeneratedText.Compact("a;\n  #if X\n b\n#endif\n");

        Assert.Equal("a;\n#if X\nb\n#endif\n", compact);
        Assert.Equal(compact, GeneratedText.Compact(compact));
    }

    [Fact(DisplayName = "a hash that does not start its line is no directive, and only #if, #elif, #else and #endif "
                        + "are conditional compilation")]
    public void Only_a_hash_that_starts_a_line_is_a_directive()
    {
        Assert.DoesNotContain(CodeLexer.Lex("a #if X\nb"), t => t.Kind == CodeToken.Kinds.Directive);
        Assert.False(GeneratedText.HasConditionalCompilation("a #if X\nb"));
        Assert.False(GeneratedText.HasConditionalCompilation("#region r\n#pragma warning disable X\n#nullable enable"));
        Assert.False(GeneratedText.HasConditionalCompilation("// #if X\nvar s = \"\n#if X\n\";"));
        Assert.All(new[] { "#if X", "  #elif X", "\t#else", "#endif", "#if(X)" },
            line => Assert.True(GeneratedText.HasConditionalCompilation("a\n" + line + "\nb"), line));
    }

    [Theory(DisplayName = "an unterminated literal or block comment is one Malformed token from where it starts to "
                          + "the end of the text")]
    [InlineData("F(\"a, b", "\"a, b")]
    [InlineData("F(a) /* x , y", "/* x , y")]
    [InlineData("F(@\"a, b", "@\"a, b")]
    [InlineData("F($\"{x", "$\"{x")]
    [InlineData("F($@\"{x(", "$@\"{x(")]
    [InlineData("x = \"\"\"raw", "\"\"\"raw")]
    [InlineData("F('a", "'a")]
    [InlineData("y = \"a\nb\"", "\"a\nb\"")]
    public void An_unterminated_literal_is_malformed(string text, string rest)
    {
        var tokens = CodeLexer.Lex(text);

        Assert.Equal(CodeToken.Kinds.Malformed, tokens[^1].Kind);
        Assert.Equal(rest, tokens[^1].Text);
        Assert.Equal(text, string.Concat(tokens.Select(t => t.Text)));
        Assert.DoesNotContain(tokens.Take(tokens.Count - 1), t => t.Kind == CodeToken.Kinds.Malformed);
    }

    [Theory(DisplayName = "a line comment carries its own line end and the code after it is lexed as code")]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    public void A_comment_ends_at_its_line_end_and_the_code_after_it_is_code(string end)
    {
        var tokens = CodeLexer.Lex("// c" + end + "F(a)");

        Assert.Equal(("// c" + end, CodeToken.Kinds.Comment), (tokens[0].Text, tokens[0].Kind));
        Assert.Equal(["F", "(", "a", ")"], CodeTexts("// c" + end + "F(a)"));
    }

    [Fact(DisplayName = "a suffix after a string is a token of its own, and a letter outside ASCII is part of a word")]
    public void A_suffix_and_a_non_ascii_letter()
    {
        var suffixed = CodeLexer.Lex("\"x\"u8");
        var word = CodeLexer.Lex("caf\u00e9 \u00f1");

        Assert.Equal([("\"x\"", CodeToken.Kinds.String), ("u8", CodeToken.Kinds.Word)],
            suffixed.Select(t => (t.Text, t.Kind)));
        Assert.Equal(["caf\u00e9", "\u00f1"], CodeTexts("caf\u00e9 \u00f1"));
        Assert.Equal(3, word.Count);
    }

    [Theory(DisplayName = "an escape that is not a C# escape, or a unicode escape of the wrong length, ends no char")]
    [InlineData("'\\u00'")]
    [InlineData("'\\u00411'")]
    [InlineData("'\\U0041'")]
    [InlineData("'\\q'")]
    [InlineData("'\\x'")]
    [InlineData("'\\x12345'")]
    public void A_bad_escape_is_malformed(string literal)
    {
        var token = Assert.Single(CodeLexer.Lex(literal));

        Assert.Equal(CodeToken.Kinds.Malformed, token.Kind);
    }

    [Theory(DisplayName = "a quote in an interpolation hole that starts no char literal leaves the string "
                          + "unterminated")]
    [InlineData("$\"{ 'ab' }\"")]
    [InlineData("$\"{ '' }\"")]
    [InlineData("$@\"{ '\\q' }\"")]
    [InlineData("$$\"\"\"{{ 'ab' }}\"\"\"")]
    public void A_bad_char_in_a_hole_is_malformed(string literal)
    {
        var token = Assert.Single(CodeLexer.Lex(literal));

        Assert.Equal(CodeToken.Kinds.Malformed, token.Kind);
    }

    [Theory(DisplayName = "a directive starts a line after any white space, a form feed and a vertical tab included")]
    [InlineData("\f")]
    [InlineData("\v")]
    [InlineData(" \f\t ")]
    [InlineData("\u00a0")]
    public void A_directive_follows_any_white_space(string blank)
    {
        var text = "a\n" + blank + "#if X\nb\n";

        Assert.True(GeneratedText.HasConditionalCompilation(text));
        Assert.Equal(CodeToken.Kinds.Directive, CodeLexer.Lex(text)[2].Kind);
        Assert.Equal("a\n#if X\nb", GeneratedText.Compact(text));
    }

    [Fact(DisplayName = "a number has at most one point: 1.2.3 is 1.2 and .3, and a member call on a number stays one")]
    public void A_number_has_one_point()
    {
        Assert.Equal(["1.2", ".3"], CodeTexts("1.2.3"));
        Assert.Equal(["1.5", ".", "ToString", "(", ")"], CodeTexts("1.5.ToString()"));
        Assert.Equal(["0x1F", ".", "ToString"], CodeTexts("0x1F.ToString"));
    }
}
