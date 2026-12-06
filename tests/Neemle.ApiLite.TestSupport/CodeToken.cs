namespace Neemle.ApiLite.Tests;

// One token of C# text as CodeLexer reads it. A String is a whole literal (regular, verbatim, interpolated or raw, with
// every hole and every string nested in a hole), a Comment and a Directive carry their line end, Malformed is an
// unterminated literal or block comment through the end of the text, and Space is a run of white space.
internal readonly record struct CodeToken(CodeToken.Kinds Kind, string Text)
{
    internal enum Kinds
    {
        Word,
        Punct,
        String,
        Char,
        Comment,
        Directive,
        Malformed,
        Space,
    }

    internal bool IsCode => Kind is Kinds.Word or Kinds.Punct or Kinds.String or Kinds.Char;
}
