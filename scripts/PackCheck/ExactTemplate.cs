using Neemle.ApiLite.Tests;

namespace PackCheck;

// A token template of generated code: the code tokens of the template text (comments, white space and line breaks do
// not count, the shared lexer reads both texts) must equal the tokens of the generated text one for one. The only free
// parts are placeholders, written `§name` in the template: a name that starts with `s_` stands for one plain string
// literal (a regular string with no escape in it), any other name for one identifier (never a verbatim @name) and every
// use of a name must be the same identifier. Anything else, a token added, removed, moved or spelled another way, is a
// mismatch, and the first token that differs is reported.
internal sealed class ExactTemplate
{
    private readonly record struct Slot(string Text, bool Free);

    private readonly List<Slot> slots = [];

    internal ExactTemplate(string template)
    {
        var tokens = GeneratedText.Code(template);
        for (var i = 0; i < tokens.Count; i++)
        {
            var placeholder = tokens[i].Text == "§" && i + 1 < tokens.Count;
            slots.Add(placeholder ? new Slot(tokens[++i].Text, true) : new Slot(tokens[i].Text, false));
        }
    }

    internal int Length => slots.Count;

    // The position in the template of the first token that is the literal; -1 when there is none.
    internal int IndexOf(string literal) => slots.FindIndex(s => !s.Free && s.Text == literal);

    // Null when the tokens from `at` equal the template; else where the first difference is.
    internal string? Mismatch(IReadOnlyList<CodeToken> actual, int at)
    {
        var bound = new Dictionary<string, string>();
        for (var k = 0; k < slots.Count; k++)
        {
            var found = at + k >= 0 && at + k < actual.Count ? actual[at + k] : default;
            if (Fits(slots[k], found, bound)) continue;
            var wanted = slots[k].Free ? $"a placeholder `{slots[k].Text}`" : $"`{slots[k].Text}`";
            var shown = found.Text is null ? "the end of the text" : $"`{found.Text}`";
            return $"at token {k + 1} of {slots.Count}: expected {wanted}, found {shown}";
        }

        return null;
    }

    private static bool Fits(Slot want, CodeToken have, Dictionary<string, string> bound)
    {
        if (have.Text is null) return false;
        if (!want.Free) return have.Text == want.Text;
        if (want.Text.StartsWith("s_", StringComparison.Ordinal)) return IsPlainString(have);
        var identifier = have.Kind == CodeToken.Kinds.Word && !have.Text.StartsWith('@');
        return identifier && bound.TryAdd(want.Text, have.Text) || (identifier && bound[want.Text] == have.Text);
    }

    // A regular string literal with no escape in it.
    internal static bool IsPlainString(CodeToken token) =>
        token.Kind == CodeToken.Kinds.String && token.Text.StartsWith('"') && !token.Text.StartsWith("\"\"\"")
        && !token.Text.Contains('\\');
}
