namespace Neemle.ApiLite.Tests;

// A small, linear lexer for generated C#: enough to tell code from strings, char literals, comments and directives, and
// to keep two tokens apart that would otherwise read as one. Neither the generator nor a test reaches for a regular
// expression to look inside a literal.
//
// Time and stack follow the length of the text. A run of $ and @ is read once, wherever it stands; strings nested in
// the holes of interpolated strings are read by recursion that stops at MaxDepth, and deeper text is a literal that
// never ends (Malformed), so hostile text cannot run the stack out.
internal static class CodeLexer
{
    internal static List<CodeToken> Lex(string text) => new Reader(text).Lex();

    private sealed class Reader(string t)
    {
        private const int NotAString = -2;

        private const int Unterminated = -1;

        // How deep strings may nest in the holes of interpolated strings.
        private const int MaxDepth = 32;

        // Longest first, so that the first match is the longest.
        private static readonly string[] Operators =
        [
            ">>>=", "<<=", ">>=", ">>>", "...", "??=", "=>", "??", "?.", "?[", "::", "->", "++", "--", "&&", "||", "==",
            "!=", "<=", ">=", "<<", ">>", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "..",
        ];

        // The end of the run of $ and @ that holds the position being read, and the last @ of that run: the run is
        // measured when it is first met and not again.
        private int prefixEnd = -1;

        private int lastAt = -1;

        // The quotes that follow that run.
        private int quotesAfter;

        internal List<CodeToken> Lex()
        {
            var tokens = new List<CodeToken>();
            for (var i = 0; i < t.Length;)
            {
                var (kind, end) = Next(i);
                tokens.Add(new CodeToken(kind, t[i..end]));
                i = end;
            }

            return tokens;
        }

        // The token at i: trivia (white space, a directive, a comment), else a literal (string, char), else an atom
        // (number, word, operator). Each step answers null when the text at i is not what it reads.
        private (CodeToken.Kinds Kind, int End) Next(int i) => Trivia(i) ?? Literal(i) ?? Atom(i);

        private (CodeToken.Kinds Kind, int End)? Trivia(int i)
        {
            var c = t[i];
            if (char.IsWhiteSpace(c)) return (CodeToken.Kinds.Space, While(i, char.IsWhiteSpace));
            if (c == '#' && LineStart(i)) return (CodeToken.Kinds.Directive, LineEnd(i));
            if (c == '/' && At(i + 1) == '/') return (CodeToken.Kinds.Comment, LineEnd(i));
            if (c == '/' && At(i + 1) == '*') return BlockComment(i);
            return null;
        }

        private (CodeToken.Kinds Kind, int End)? Literal(int i)
        {
            var literal = StringEnd(i, 0);
            if (literal == Unterminated) return (CodeToken.Kinds.Malformed, t.Length);
            if (literal != NotAString) return (CodeToken.Kinds.String, literal);
            if (t[i] == '\'') return CharToken(i);
            return null;
        }

        private (CodeToken.Kinds Kind, int End) Atom(int i)
        {
            var c = t[i];
            if (char.IsDigit(c) || (c == '.' && char.IsDigit(At(i + 1)))) return (CodeToken.Kinds.Word, NumberEnd(i));
            if (IsWordStart(i)) return (CodeToken.Kinds.Word, WordEnd(i));
            return (CodeToken.Kinds.Punct, i + OperatorLength(i));
        }

        // A char literal, or the rest of the text when the quote starts none: it never ends.
        private (CodeToken.Kinds Kind, int End) CharToken(int i)
        {
            var end = CharEnd(i);
            return end > 0 ? (CodeToken.Kinds.Char, end) : (CodeToken.Kinds.Malformed, t.Length);
        }

        private (CodeToken.Kinds Kind, int End) BlockComment(int i)
        {
            var close = t.IndexOf("*/", i + 2, StringComparison.Ordinal);
            return close < 0 ? (CodeToken.Kinds.Malformed, t.Length) : (CodeToken.Kinds.Comment, close + 2);
        }

        private char At(int i) => i >= 0 && i < t.Length ? t[i] : '\0';

        private static bool IsNewline(char c) => c is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029';

        private int While(int i, Func<char, bool> keep)
        {
            while (i < t.Length && keep(t[i])) i++;
            return i;
        }

        private int RunLength(int i, char c) => While(i, x => x == c) - i;

        // The text of a line is only white space (any, form feed included) before the token that starts a directive.
        private bool LineStart(int i)
        {
            var j = i - 1;
            while (j >= 0 && char.IsWhiteSpace(t[j]) && !IsNewline(t[j])) j--;
            return j < 0 || IsNewline(t[j]);
        }

        // The end of the line a comment or a directive is on, its line end included (\r\n counts as one).
        private int LineEnd(int i)
        {
            var j = While(i, c => !IsNewline(c));
            if (j >= t.Length) return t.Length;
            return t[j] == '\r' && At(j + 1) == '\n' ? j + 2 : j + 1;
        }

        private bool IsWordStart(int i) =>
            char.IsLetter(t[i]) || t[i] == '_' || (t[i] == '@' && (char.IsLetter(At(i + 1)) || At(i + 1) == '_'));

        private int WordEnd(int i) => While(i + 1, c => char.IsLetterOrDigit(c) || c == '_');

        // A number takes its letters and digits, one point and only when a digit follows it (1.5, .5, never 1.ToString
        // and never 1.2.3, which is 1.2 and .3), and a sign only after the exponent letter of a decimal number (1e+5,
        // never the E of 0x1E+5).
        private int NumberEnd(int i)
        {
            var start = i;
            var hex = At(i) == '0' && At(i + 1) is 'x' or 'X';
            var point = false;
            while (i < t.Length)
            {
                if (FractionPoint(i, hex, point)) point = true;
                else if (!NumberChar(i, start, hex)) break;
                i++;
            }

            return i;
        }

        private bool FractionPoint(int i, bool hex, bool point) =>
            t[i] == '.' && !hex && !point && char.IsDigit(At(i + 1));

        private bool NumberChar(int i, int start, bool hex) =>
            char.IsLetterOrDigit(t[i]) || t[i] == '_' || ExponentSign(i, start, hex);

        private bool ExponentSign(int i, int start, bool hex) =>
            !hex && i > start && t[i] is '+' or '-' && t[i - 1] is 'e' or 'E' && char.IsDigit(At(i + 1));

        private int OperatorLength(int i)
        {
            foreach (var op in Operators)
                if (string.CompareOrdinal(t, i, op, 0, op.Length) == 0) return op.Length;
            return 1;
        }

        // The end of the char literal at i, or -1 when the quote starts none.
        private int CharEnd(int i)
        {
            if (At(i + 1) == '\\') return CharEscapeEnd(i + 2);
            var plain = i + 2 < t.Length && t[i + 1] != '\'' && !IsNewline(t[i + 1]) && t[i + 2] == '\'';
            return plain ? i + 3 : -1;
        }

        // The end of the char literal whose escape starts at k (the character after the backslash): a simple escape,
        // \u with four hex digits, \U with eight, \x with one to four; -1 for any other.
        private int CharEscapeEnd(int k)
        {
            var digits = At(k) switch { 'u' => 4, 'U' => 8, 'x' => 4, _ => 0 };
            var end = digits == 0 ? k + 1 : While(k + 1, Uri.IsHexDigit);
            return EscapeCounted(k, end, digits) && At(end) == '\'' ? end + 1 : -1;
        }

        // Whether what stands from k to `end` is one escape: a simple one when no digits are expected, else the digits
        // expected (one to four after \x, the exact number after \u and \U).
        private bool EscapeCounted(int k, int end, int digits)
        {
            var count = end - k - 1;
            var simple = digits == 0 && "'\"\\0abfnrtv".Contains(At(k));
            return simple || (digits > 0 && (At(k) == 'x' ? count >= 1 && count <= 4 : count == digits));
        }

        // The end of the string literal that starts at i (at its $ or @ prefix, or at its quote), NotAString when none
        // does, Unterminated when it never ends or nests deeper than MaxDepth.
        private int StringEnd(int i, int depth)
        {
            if (t[i] is not ('$' or '@' or '"')) return NotAString;
            var prefix = Prefix(i);
            var quotesAt = i + prefix.Length;
            if (At(quotesAt) != '"' || prefix.Kind == PrefixKind.None) return NotAString;
            return depth > MaxDepth ? Unterminated : StringBody(prefix, quotesAt, depth);
        }

        // The end of the string whose opening quotes start at quotesAt, read as its prefix says.
        private int StringBody(PrefixInfo prefix, int quotesAt, int depth)
        {
            var quotes = RunLength(quotesAt, '"');
            if (IsRaw(prefix, quotes)) return RawEnd(quotesAt, quotes, prefix.Dollars, depth);
            return prefix.Verbatim
                ? VerbatimEnd(quotesAt + 1, prefix.Dollars > 0, depth)
                : RegularEnd(quotesAt + 1, prefix.Dollars > 0, depth);
        }

        private static bool IsRaw(PrefixInfo prefix, int quotes) =>
            prefix.Kind == PrefixKind.Raw || (prefix.Dollars == 0 && !prefix.Verbatim && quotes >= 3);

        private enum PrefixKind { None, Plain, Raw }

        private readonly record struct PrefixInfo(PrefixKind Kind, int Length, int Dollars, bool Verbatim);

        // What the run of $ and @ from i to its end can start. Plain: nothing, $, @, $@ or @$; Raw: $ repeated (a raw
        // string takes any number of them, and only when three quotes follow); anything else starts no literal.
        private PrefixInfo Prefix(int i)
        {
            if (t[i] == '"') return new PrefixInfo(PrefixKind.Plain, 0, 0, false);
            if (i >= prefixEnd) MeasureRun(i);
            var length = prefixEnd - i;
            var noAt = lastAt < i;
            if (noAt && quotesAfter >= 3)
                return new PrefixInfo(PrefixKind.Raw, length, length, false);
            if (length == 1) return new PrefixInfo(PrefixKind.Plain, 1, noAt ? 1 : 0, !noAt);
            var mixed = length == 2 && !noAt && t[i] != t[i + 1];
            return mixed
                ? new PrefixInfo(PrefixKind.Plain, 2, 1, true)
                : new PrefixInfo(PrefixKind.None, length, 0, false);
        }

        private void MeasureRun(int i)
        {
            prefixEnd = i;
            while (prefixEnd < t.Length && t[prefixEnd] is '$' or '@')
            {
                if (t[prefixEnd] == '@') lastAt = prefixEnd;
                prefixEnd++;
            }

            quotesAfter = At(prefixEnd) == '"' ? RunLength(prefixEnd, '"') : 0;
        }

        private int RegularEnd(int i, bool interpolated, int depth)
        {
            while (i < t.Length)
            {
                var c = t[i];
                if (c == '"') return i + 1;
                if (IsNewline(c)) return Unterminated;
                if (c == '\\') i += 2;
                else if (interpolated && c == '{') i = Hole(i, 1, depth);
                else i++;
                if (i < 0) return Unterminated;
            }

            return Unterminated;
        }

        private int VerbatimEnd(int i, bool interpolated, int depth)
        {
            while (i < t.Length)
            {
                var c = t[i];
                if (c == '"' && At(i + 1) != '"') return i + 1;
                if (c == '"') i += 2;
                else if (interpolated && c == '{') i = Hole(i, 1, depth);
                else i++;
                if (i < 0) return Unterminated;
            }

            return Unterminated;
        }

        // A raw string of `quotes` quotes and `dollars` dollars: it ends at a run of that many quotes, and a run of
        // `dollars` or more braces opens a hole.
        private int RawEnd(int open, int quotes, int dollars, int depth)
        {
            var i = open + quotes;
            while (i < t.Length)
            {
                if (t[i] == '"')
                {
                    var run = RunLength(i, '"');
                    if (run >= quotes) return i + quotes;
                    i += run;
                }
                else if (dollars > 0 && t[i] == '{')
                {
                    var run = RunLength(i, '{');
                    i = run >= dollars ? HoleBody(i + run, dollars, depth) : i + run;
                }
                else i++;
                if (i < 0) return Unterminated;
            }

            return Unterminated;
        }

        // A hole of an interpolated string whose opening brace is at i: a doubled brace is text, anything else a hole.
        private int Hole(int i, int braces, int depth) => At(i + 1) == '{' ? i + 2 : HoleBody(i + 1, braces, depth);

        // The index after the hole whose body starts at i, -1 when it never closes. Strings, char literals and
        // comments inside it are skipped whole, so a quote or a brace in one of them ends nothing; a brace of the code
        // itself (an initializer, a lambda) opens and closes inside the hole; the first colon outside parentheses and
        // braces starts the format, which is text to the end of the hole. A run of closing braces is read once, as a
        // run: the braces of the code take as many as are open and the rest ends the hole when it is wide enough.
        private int HoleBody(int i, int braces, int depth)
        {
            var nest = new Nest();
            while (i < t.Length)
            {
                if (t[i] == '}')
                {
                    var run = RunLength(i, '}');
                    var rest = nest.Close(run);
                    if (rest >= braces) return i + run - rest + braces;
                    i += run;
                    continue;
                }

                nest.Count(t[i]);
                if (IsFormatColon(i, nest)) return FormatEnd(i + 1, braces);
                var skipped = SkipLiteral(i, depth);
                if (skipped < 0) return -1;
                i = skipped > 0 ? skipped : i + 1;
            }

            return -1;
        }

        // The brackets of the code of a hole that are open: braces of its own (an initializer, a lambda) and the depth
        // of ( and [.
        private struct Nest
        {
            internal int Open;

            internal int Parens;

            // A run of closing braces closes as many open braces as there are; the number of braces left over.
            internal int Close(int run)
            {
                var closed = Math.Min(run, Open);
                Open -= closed;
                return run - closed;
            }

            internal void Count(char c)
            {
                if (c == '{') Open++;
                else if (c is '(' or '[') Parens++;
                else if (c is ')' or ']') Parens = Math.Max(0, Parens - 1);
            }

            internal readonly bool Bare => Parens == 0 && Open == 0;
        }

        // The colon that starts the format: outside every bracket of the hole's code and no part of `::`.
        private bool IsFormatColon(int i, Nest nest) =>
            t[i] == ':' && nest.Bare && At(i - 1) != ':' && At(i + 1) != ':';

        // The end of the format specifier that starts at i: the first run of closing braces of the hole's width. Each
        // run is read once.
        private int FormatEnd(int i, int braces)
        {
            while (i < t.Length)
            {
                if (t[i] != '}')
                {
                    i++;
                    continue;
                }

                var run = RunLength(i, '}');
                if (run >= braces) return i + braces;
                i += run;
            }

            return -1;
        }

        // The end of the string, char literal or comment that starts at i inside a hole, 0 when none does, -1 when it
        // never ends (a quote that starts no char literal is one that never ends).
        private int SkipLiteral(int i, int depth)
        {
            var c = t[i];
            if (c == '/' && At(i + 1) == '*')
            {
                var close = t.IndexOf("*/", i + 2, StringComparison.Ordinal);
                return close < 0 ? -1 : close + 2;
            }

            if (c == '/' && At(i + 1) == '/') return LineEnd(i);
            if (c == '\'') return CharEnd(i);
            var literal = StringEnd(i, depth + 1);
            return literal == NotAString ? 0 : literal;
        }
    }
}
