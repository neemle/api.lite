using Neemle.ApiLite.Tests;

namespace PackCheck;

// A token template of generated code: the code tokens of the template text (comments, white space and line breaks do
// not count, the shared lexer reads both texts) must equal the tokens of the generated text one for one. The only free
// parts are placeholders, written `§name` in the template, and the prefix of the name says what may stand there:
//   s_  one plain string literal (a regular string with no escape in it);
//   l_  one local of the generated shape: `__`, lowercase letters, digits (never `_`, a keyword or a number);
//   t_  one plain type name: an ASCII identifier that is no keyword.
// Every use of a name must be the same token (a string, a local or a type alike), and two different local names (`l_`)
// never stand for the same identifier; two type or string names may stand for the same one.
// Anything else, a token added, removed, moved or spelled another way, is a mismatch, and the first token that differs
// is reported.
internal sealed class ExactTemplate
{
    private readonly record struct Slot(string Text, bool Free);

    private readonly List<Slot> slots = [];

    // The words the template writes itself: a free local may never be spelled as one of them.
    private readonly HashSet<string> written = [];

    internal ExactTemplate(string template)
    {
        var tokens = GeneratedText.Code(template);
        for (var i = 0; i < tokens.Count; i++)
        {
            var placeholder = tokens[i].Text == "§" && i + 1 < tokens.Count;
            slots.Add(placeholder ? new Slot(tokens[++i].Text, true) : new Slot(tokens[i].Text, false));
        }

        written.UnionWith(slots.Where(s => !s.Free).Select(s => s.Text));
        if (slots.Any(s => s.Free && !Kinds.Any(k => s.Text.StartsWith(k, StringComparison.Ordinal))))
            throw new ArgumentException("a placeholder of a template starts with s_, l_ or t_");
    }

    internal int Length => slots.Count;

    // The position in the template of the first token that is the literal; -1 when there is none.
    internal int IndexOf(string literal) => slots.FindIndex(s => !s.Free && s.Text == literal);

    // Null when the tokens from `at` equal the template; else where the first difference is.
    internal string? Mismatch(IReadOnlyList<CodeToken> actual, int at)
    {
        var bound = new Dictionary<string, string>();
        var owner = new Dictionary<string, string>();
        for (var k = 0; k < slots.Count; k++)
        {
            var found = at + k >= 0 && at + k < actual.Count ? actual[at + k] : default;
            if (Accepts(slots[k], found, bound, owner)) continue;
            var wanted = slots[k].Free ? $"a placeholder `{slots[k].Text}`" : $"`{slots[k].Text}`";
            var shown = found.Text is null ? "the end of the text" : $"`{found.Text}`";
            return $"at token {k + 1} of {slots.Count}: expected {wanted}, found {shown}";
        }

        return null;
    }

    private static readonly string[] Kinds = ["s_", "l_", "t_"];

    private static readonly System.Text.RegularExpressions.Regex Local = new("^__[a-z]+[0-9]*$");

    private static readonly System.Text.RegularExpressions.Regex Plain = new("^[A-Za-z_][A-Za-z0-9_]*$");

    private static readonly HashSet<string> Keywords = new(
        ("abstract as base bool break byte case catch char checked class const continue decimal default delegate do "
        + "double else enum event explicit extern false finally fixed float for foreach goto if implicit in int "
        + "interface internal is lock long namespace new null object operator out override params private protected "
        + "public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true "
        + "try typeof uint ulong unchecked unsafe ushort using virtual void volatile while").Split(' '));

    // A free local that is spelled as a word the template writes (`__stage`, `__http`, `__outcome`) is another
    // statement's name: the one binding the stage block would then read is not the one it resolved.
    private bool Accepts(
        Slot want, CodeToken have, Dictionary<string, string> bound, Dictionary<string, string> owner) =>
        Fits(want, have, bound, owner)
        && !(want.Free && want.Text.StartsWith("l_", StringComparison.Ordinal) && written.Contains(have.Text));

    private static bool Fits(
        Slot want, CodeToken have, Dictionary<string, string> bound, Dictionary<string, string> owner)
    {
        if (have.Text is null) return false;
        if (!want.Free) return have.Text == want.Text;
        if (!Shaped(want, have)) return false;
        if (bound.TryGetValue(want.Text, out var same)) return same == have.Text;
        var local = want.Text.StartsWith("l_", StringComparison.Ordinal);
        if (local && owner.ContainsKey(have.Text)) return false;
        bound[want.Text] = have.Text;
        if (local) owner[have.Text] = want.Text;
        return true;
    }

    // Whether the token is of the kind the placeholder's prefix says.
    private static bool Shaped(Slot want, CodeToken have)
    {
        if (want.Text.StartsWith("s_", StringComparison.Ordinal)) return IsPlainString(have);
        if (have.Kind != CodeToken.Kinds.Word) return false;
        return want.Text.StartsWith("l_", StringComparison.Ordinal)
            ? Local.IsMatch(have.Text)
            : Plain.IsMatch(have.Text) && !Keywords.Contains(have.Text);
    }

    // A regular string literal with no escape in it.
    internal static bool IsPlainString(CodeToken token) =>
        token.Kind == CodeToken.Kinds.String && token.Text.StartsWith('"') && !token.Text.StartsWith("\"\"\"")
        && !token.Text.Contains('\\');
}
