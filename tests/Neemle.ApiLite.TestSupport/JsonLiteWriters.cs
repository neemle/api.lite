namespace Neemle.ApiLite.Tests;

// What the generated json.lite codec writes for a type. The codec file names the writer of a type where it registers
// it, `JsonCodec<global::Wire.D>.Register(W_Wire_D_<hash>, R_Wire_D_<hash>)`, so the writer of the type itself is found
// through that link: the registration must be exactly one call whose two arguments are plain names, the writer is the
// method of that exact name that takes the type as its second parameter (of several overloads of the name, the one
// that does) and stands in the nearest scope around the registration that declares the name, and nothing else is its
// writer.
internal static class JsonLiteWriters
{
    internal sealed record Writer(string Parameter, List<CodeToken> Body)
    {
        internal bool Empty => Body.Count == 0;

        // Whether the writer writes the member by a call of its own writer parameter, as a statement, with a regular
        // string literal whose VALUE is the member (`"A\n"` is a line feed after the A, not a backslash and an n).
        // The parameter is the whole receiver: `this.w` and `other.w` are another object that is called w.
        internal bool Writes(string member)
        {
            var head = $"{Parameter}.WritePropertyName(";
            var length = GeneratedText.Code(head).Count;
            for (var at = GeneratedText.IndexOf(Body, head); at >= 0; at = GeneratedText.IndexOf(Body, head, at + 1))
                if (StartsStatement(at) && Argument(at + length, member)) return true;
            return false;
        }

        // Whether the call at `at` is a statement of its own: it stands after the end of another (`;`, a brace, the `)`
        // of an `if` or a `while`, `else`) or first, so its receiver is the whole name (not `this.w`, `global::w` or
        // `x?.w`), and it is not the body of a lambda that has not been called.
        private bool StartsStatement(int at) =>
            at == 0 || Body[at - 1].Text is ";" or "{" or "}" or ")" or "else";

        // Whether the tokens from i are one regular string literal of the member's value, then `)` and `;`.
        private bool Argument(int i, string member) =>
            i + 2 < Body.Count && Body[i].Kind == CodeToken.Kinds.String && StringValue.Of(Body[i].Text) == member
            && Body[i + 1].Text == ")" && Body[i + 2].Text == ";";

        // The names the writer writes: the one string argument of every WritePropertyName call, on any receiver and with
        // or without type arguments (the declaration of a function of that name is not a call).
        // A call whose argument is anything but one plain string literal cannot be read, so it throws.
        internal string[] Names() => JsonLiteWriters.Names(Body);
    }

    // The writer the codec registers for the type (written as in the generated text, for example global::Wire.D); an
    // empty writer when the codec registers none or twice, or the registered name is not declared as a writer of it.
    internal static Writer Of(string codec, string type)
    {
        var none = new Writer("", []);
        var code = GeneratedText.Code(codec);
        var link = $"global::Neemle.JsonLite.JsonCodec<{type}>.Register(";
        var at = GeneratedText.IndexOf(code, link);
        if (at < 0 || GeneratedText.IndexOf(code, link, at + 1) >= 0) return none;
        var i = at + GeneratedText.Code(link).Count;
        if (!TwoPlainNames(code, i)) return none;
        var declarations = GeneratedText.DeclarationsIn(code, code[i].Text, exact: true).ToList();
        foreach (var (open, close) in GeneratedText.EnclosingBraces(code, at))
            foreach (var (_, parameters, body) in declarations.Where(d => d.At > open && (close < 0 || d.At < close)))
                if (WriterOf(parameters, body, type) is { } writer) return writer;
        return none;
    }

    // Whether the registration's arguments from i are two plain names and the closing parenthesis.
    private static bool TwoPlainNames(List<CodeToken> code, int i) =>
        i + 4 < code.Count && Name(code[i]) && code[i + 1].Text == "," && Name(code[i + 2]) && code[i + 3].Text == ")";

    // A name is a word that starts as an identifier does (a letter, _ or @), not a number (the lexer reads both as
    // words), and is not one of the literals null, default, true and false.
    private static bool Name(CodeToken token) =>
        token.Kind == CodeToken.Kinds.Word && (char.IsLetter(token.Text[0]) || token.Text[0] is '_' or '@')
        && token.Text is not ("null" or "default" or "true" or "false");

    // The writer when the parameters are (a name, then the type, and nothing more); null otherwise.
    private static Writer? WriterOf(List<CodeToken> parameters, List<CodeToken> body, string type)
    {
        var comma = parameters.FindIndex(t => t.Text == ",");
        var typeAt = comma + 1;
        var typed = comma > 0 && GeneratedText.IndexOf(parameters, type, typeAt) == typeAt
            && parameters.Count == typeAt + GeneratedText.Code(type).Count + 1;
        return typed ? new Writer(parameters[comma - 1].Text, body) : null;
    }

    internal static string[] Names(IReadOnlyList<CodeToken> body)
    {
        var names = new List<string>();
        var (declared, pairs) = (GeneratedText.DeclaredNames(body), GeneratedText.Pairs.Of(body));
        for (var i = 0; i + 1 < body.Count; i++)
        {
            var open = body[i].Text == "WritePropertyName" ? GeneratedText.ParameterOpen(body, pairs, i + 1) : -1;
            if (open < 0 || declared.Contains(i)) continue;
            var plain = open + 2 < body.Count && body[open + 1].Kind == CodeToken.Kinds.String
                && body[open + 2].Text == ")" && Plain(body[open + 1].Text);
            if (!plain) throw new InvalidOperationException("WritePropertyName without one plain string argument");
            names.Add(body[open + 1].Text[1..^1]);
        }

        return [.. names.Order(StringComparer.Ordinal)];
    }

    // A regular string literal with no escape in it: its value is the text between the quotes.
    private static bool Plain(string literal) =>
        literal.Length >= 2 && literal[0] == '"' && literal[^1] == '"' && !literal[1..^1].Contains('"')
        && !literal.Contains('\\');
}
