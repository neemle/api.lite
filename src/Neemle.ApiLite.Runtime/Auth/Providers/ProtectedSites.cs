using System.Globalization;

namespace Neemle.ApiLite;

internal readonly record struct ProtectedSites(int Count, string List)
{
    private const string MoreSeparator = " and ";
    private const string MoreSuffix = " more";

    internal static ProtectedSites Of(IEnumerable<ApiLiteRequirement> requirements)
    {
        var named = new List<string>();
        var more = 0;
        foreach (var requirement in requirements.Where(r => r.Service == typeof(IAuthenticator) && r.Schemes is null))
        {
            var (names, extra) = Split(requirement.NeededBy);
            named.AddRange(names);
            more += extra;
        }

        var list = string.Join(", ", named) + (more > 0 ? MoreSeparator + more.ToString(CultureInfo.InvariantCulture) + MoreSuffix : "");
        return new ProtectedSites(named.Count + more, list);
    }

    private static (string[] Names, int More) Split(string neededBy)
    {
        var at = neededBy.LastIndexOf(MoreSeparator, StringComparison.Ordinal);
        if (at > 0
            && neededBy.EndsWith(MoreSuffix, StringComparison.Ordinal)
            && int.TryParse(
                neededBy.AsSpan(at + MoreSeparator.Length, neededBy.Length - at - MoreSeparator.Length - MoreSuffix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out var more))
        {
            return (neededBy[..at].Split(", "), more);
        }

        return (neededBy.Split(", "), 0);
    }
}
