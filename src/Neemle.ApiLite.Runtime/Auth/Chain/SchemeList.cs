namespace Neemle.ApiLite;

// The providers one action allows, as [Authorize(Scheme = "a,b")] writes them: split on ',' with nothing trimmed and
// compared ordinally. An element that is no provider name is refused at start-up, never repaired.
internal static class SchemeList
{
    internal static string[] Names(string list) => list.Split(',', StringSplitOptions.TrimEntries);

    // Read on the request path and once per restricted tool of a tool list, so it allocates nothing.
    internal static bool Permits(string list, string? principalScheme)
    {
        if (principalScheme is null) return false;
        var names = list.AsSpan();
        foreach (var name in names.Split(','))
        {
            if (names[name].Trim().Equals(principalScheme, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
