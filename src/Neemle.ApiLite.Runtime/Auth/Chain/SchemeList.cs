namespace Neemle.ApiLite;

// The providers one action allows, as [Authorize(Scheme = "a,b")] writes them: split on ',' with nothing trimmed and
// compared ordinally. An element that is no provider name is refused at start-up, never repaired.
internal static class SchemeList
{
    internal static string[] Names(string list) => list.Split(',');

    internal static bool Permits(string list, string? principalScheme) =>
        Names(list).Any(name => string.Equals(name, principalScheme, StringComparison.Ordinal));
}
