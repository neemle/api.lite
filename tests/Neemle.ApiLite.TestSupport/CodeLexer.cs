namespace Neemle.ApiLite.Tests;

// A small, linear lexer for generated C#: enough to tell code from strings, char literals, comments and directives, and
// to keep two tokens apart that would otherwise read as one. Neither the generator nor a test reaches for a regular
// expression to look inside a literal.
internal static class CodeLexer
{
    private const int NotAString = -2;

    private const int Unterminated = -1;

    // How deep strings may nest in the holes of interpolated strings. Deeper text is a literal that never ends: the
    // lexer is recursive over holes, and a refusal costs less than a stack that runs out on hostile text.
    private const int MaxDepth = 32;

    // Longest first, so that the first match is the longest.
    private static readonly string[] Operators =
    [
        ">>>=", "<<=", ">>=", ">>>", "...", "??=", "=>", "??", "?.", "?[", "::", "->", "++", "--", "&&", "||", "==",
        "!=", "<=", ">=", "<<", ">>", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "..",
    ];

    internal static List<CodeToken> Lex(string text)
    {
        var tokens = new List<CodeToken>();
        for (var i = 0; i < text.Length;)
        {
            var (kind, end) = Next(text, i);
            tokens.Add(new CodeToken(kind, text[i..end]));
            i = end;
        }

        return tokens;
    }

    private static (CodeToken.Kinds Kind, int End) Next(string t, int i)
    {
        var c = t[i];
        if (char.IsWhiteSpace(c)) return (CodeToken.Kinds.Space, While(t, i, char.IsWhiteSpace));
        if (c == '#' && LineStart(t, i)) return (CodeToken.Kinds.Directive, LineEnd(t, i));
        if (c == '/' && At(t, i + 1) == '/') return (CodeToken.Kinds.Comment, LineEnd(t, i));
        if (c == '/' && At(t, i + 1) == '*') return BlockComment(t, i);
        var literal = StringEnd(t, i, 0);
        if (literal != NotAString)
            return literal == Unterminated ? (CodeToken.Kinds.Malformed, t.Length) : (CodeToken.Kinds.String, literal);
        var character = c == '\'' ? CharEnd(t, i) : -1;
        if (character > 0) return (CodeToken.Kinds.Char, character);
        if (char.IsDigit(c)) return (CodeToken.Kinds.Word, NumberEnd(t, i));
        if (IsWordStart(t, i)) return (CodeToken.Kinds.Word, WordEnd(t, i));
        return (CodeToken.Kinds.Punct, i + OperatorLength(t, i));
    }

    private static (CodeToken.Kinds Kind, int End) BlockComment(string t, int i)
    {
        var close = t.IndexOf("*/", i + 2, StringComparison.Ordinal);
        return close < 0 ? (CodeToken.Kinds.Malformed, t.Length) : (CodeToken.Kinds.Comment, close + 2);
    }

    private static char At(string t, int i) => i < t.Length ? t[i] : '\0';

    private static bool IsNewline(char c) => c is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029';

    private static int While(string t, int i, Func<char, bool> keep)
    {
        while (i < t.Length && keep(t[i])) i++;
        return i;
    }

    private static int RunLength(string t, int i, char c) => While(t, i, x => x == c) - i;

    // The text of a line is only blank before the token that starts a directive.
    private static bool LineStart(string t, int i)
    {
        var j = i - 1;
        while (j >= 0 && t[j] is ' ' or '\t') j--;
        return j < 0 || IsNewline(t[j]);
    }

    // The end of the line a comment or a directive is on, its line end included (\r\n counts as one).
    private static int LineEnd(string t, int i)
    {
        var j = While(t, i, c => !IsNewline(c));
        if (j >= t.Length) return t.Length;
        return t[j] == '\r' && At(t, j + 1) == '\n' ? j + 2 : j + 1;
    }

    private static bool IsWordStart(string t, int i) =>
        char.IsLetter(t[i]) || t[i] == '_' || (t[i] == '@' && (char.IsLetter(At(t, i + 1)) || At(t, i + 1) == '_'));

    private static int WordEnd(string t, int i) =>
        While(t, i + 1, c => char.IsLetterOrDigit(c) || c == '_');

    // A number takes its letters and digits, and a point only when a digit follows it (1.5, never 1.ToString).
    private static int NumberEnd(string t, int i)
    {
        while (i < t.Length && IsNumberChar(t, i)) i++;
        return i;
    }

    private static bool IsNumberChar(string t, int i) =>
        char.IsLetterOrDigit(t[i]) || t[i] == '_' || (t[i] == '.' && char.IsDigit(At(t, i + 1)));

    private static int OperatorLength(string t, int i)
    {
        foreach (var op in Operators)
            if (string.CompareOrdinal(t, i, op, 0, op.Length) == 0) return op.Length;
        return 1;
    }

    // The end of the char literal at i, or -1 when the quote starts none.
    private static int CharEnd(string t, int i)
    {
        if (At(t, i + 1) == '\\') return CharEscapeEnd(t, i + 2);
        var plain = i + 2 < t.Length && t[i + 1] != '\'' && !IsNewline(t[i + 1]) && t[i + 2] == '\'';
        return plain ? i + 3 : -1;
    }

    private static int CharEscapeEnd(string t, int k)
    {
        var digits = At(t, k) switch { 'u' => 4, 'U' => 8, 'x' => 4, _ => 0 };
        var end = digits == 0 ? k + 1 : While(t, k + 1, Uri.IsHexDigit);
        var counted = digits == 0 || (end - k - 1 >= 1 && end - k - 1 <= digits);
        return counted && At(t, end) == '\'' ? end + 1 : -1;
    }

    // The end of the string literal that starts at i, NotAString when none does, Unterminated when it never ends.
    // The prefix is read for at most five characters: a longer run starts no literal, and reading all of a long run at
    // every one of its positions would be quadratic.
    private static int StringEnd(string t, int i, int depth)
    {
        var j = i;
        while (j < t.Length && j - i < 5 && t[j] is '$' or '@') j++;
        if (j - i > 4 || At(t, j) != '"') return NotAString;
        if (depth > MaxDepth) return Unterminated;
        var dollars = t.AsSpan(i, j - i).Count('$');
        var verbatim = t.AsSpan(i, j - i).Contains('@');
        var quotes = RunLength(t, j, '"');
        if (!verbatim && quotes >= 3) return RawEnd(t, j, quotes, dollars, depth);
        return verbatim ? VerbatimEnd(t, j + 1, dollars > 0, depth) : RegularEnd(t, j + 1, dollars > 0, depth);
    }

    private static int RegularEnd(string t, int i, bool interpolated, int depth)
    {
        while (i < t.Length)
        {
            var c = t[i];
            if (c == '"') return i + 1;
            if (IsNewline(c)) return Unterminated;
            if (c == '\\') i += 2;
            else if (interpolated && c == '{') i = Hole(t, i, 1, depth);
            else i++;
            if (i < 0) return Unterminated;
        }

        return Unterminated;
    }

    private static int VerbatimEnd(string t, int i, bool interpolated, int depth)
    {
        while (i < t.Length)
        {
            var c = t[i];
            if (c == '"' && At(t, i + 1) != '"') return i + 1;
            if (c == '"') i += 2;
            else if (interpolated && c == '{') i = Hole(t, i, 1, depth);
            else i++;
            if (i < 0) return Unterminated;
        }

        return Unterminated;
    }

    // A raw string of `quotes` quotes and `dollars` dollars: it ends at a run of that many quotes, and a run of
    // `dollars` or more braces opens a hole.
    private static int RawEnd(string t, int open, int quotes, int dollars, int depth)
    {
        var i = open + quotes;
        while (i < t.Length)
        {
            if (t[i] == '"')
            {
                var run = RunLength(t, i, '"');
                if (run >= quotes) return i + quotes;
                i += run;
            }
            else if (dollars > 0 && t[i] == '{')
            {
                var run = RunLength(t, i, '{');
                i = run >= dollars ? HoleBody(t, i + run, dollars, depth) : i + run;
            }
            else i++;
            if (i < 0) return Unterminated;
        }

        return Unterminated;
    }

    // A hole of an interpolated string whose opening brace is at i: a doubled brace is text, anything else is a hole.
    private static int Hole(string t, int i, int braces, int depth) =>
        At(t, i + 1) == '{' ? i + 2 : HoleBody(t, i + 1, braces, depth);

    // The index after the hole whose body starts at i. Strings and char literals inside it are skipped whole, so a
    // quote or a brace in one of them ends nothing. -1 when the hole never closes.
    private static int HoleBody(string t, int i, int braces, int depth)
    {
        var depth = 1;
        while (i < t.Length)
        {
            var c = t[i];
            if (braces == 1 && c == '{') depth++;
            if (braces == 1 && c == '}' && --depth == 0) return i + 1;
            if (braces > 1 && c == '}' && RunLength(t, i, '}') >= braces) return i + braces;
            var nested = c == '\'' ? CharEnd(t, i) : StringEnd(t, i, depth + 1);
            if (c != '\'' && nested == Unterminated) return -1;
            i = nested > 0 ? nested : i + 1;
        }

        return -1;
    }
}
