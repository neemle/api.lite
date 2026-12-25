namespace Neemle.ApiLite;

internal static class McpDisplayName
{
    private const int Shown = 64;

    internal static string Of(string? name) => string.IsNullOrEmpty(name)
        ? "(no name)"
        : string.Concat(name.Take(Shown).Select(c => char.IsControl(c) ? '?' : c));
}
