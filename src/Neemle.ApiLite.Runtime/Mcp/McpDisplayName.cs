namespace Neemle.ApiLite;

internal static class McpDisplayName
{
    private const int Shown = 64;

    internal static string Of(string? name) => string.IsNullOrEmpty(name)
        ? "(no name)"
        : string.Concat(name.Take(Length(name)).Select(c => char.IsControl(c) ? '?' : c));

    private static int Length(string name)
    {
        var at = 0;
        for (var shown = 0; shown < Shown && at < name.Length; shown++) at += char.IsSurrogatePair(name, at) ? 2 : 1;
        return at;
    }
}
