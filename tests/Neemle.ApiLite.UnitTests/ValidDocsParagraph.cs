namespace Neemle.ApiLite.Tests;

// The [Valid] paragraph of docs/diagnostics.md, cut from the text as the caller holds it.
internal static class ValidDocsParagraph
{
    internal static string Cut(string doc)
    {
        var start = doc.IndexOf("`[Valid]` is checked this way too", StringComparison.Ordinal);
        return doc[start..doc.IndexOf("whose validator is not called.", start, StringComparison.Ordinal)];
    }
}
