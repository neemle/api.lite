using System.Security.Claims;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class DelegatedClaimValues
{
    private const string Audience = "aud";
    private const string Scope = "scope";
    private const string Scp = "scp";
    private const string MappedScp = "http://schemas.microsoft.com/identity/claims/scope";

    internal static string? SubjectOf(IReadOnlyList<Claim> claims, string? configured) =>
        configured is null
            ? Values(claims, ClaimTypes.NameIdentifier).FirstOrDefault() ?? Values(claims, "sub").FirstOrDefault()
            : Values(claims, configured).FirstOrDefault();

    internal static IReadOnlyList<string>? ScopesOf(IReadOnlyList<Claim> claims)
    {
        var values = Values(claims, Scope).ToList();
        if (!TryExpand(Values(claims, Scp).Concat(Values(claims, MappedScp)), values)) return null;
        return Distinct(values.SelectMany(v => v.Split(' ')));
    }

    internal static IReadOnlyList<string>? AudiencesOf(IReadOnlyList<Claim> claims)
    {
        var values = new List<string>();
        return TryExpand(Values(claims, Audience), values) ? Distinct(values) : null;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Allowed(
        IReadOnlyList<Claim> claims, IReadOnlyList<string> allowlist) =>
        claims.Where(c => (c.Type == Audience || allowlist.Contains(c.Type)) && !string.IsNullOrWhiteSpace(c.Value))
            .GroupBy(c => c.Type, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(c => c.Value)], StringComparer.Ordinal);

    private static IEnumerable<string> Values(IReadOnlyList<Claim> claims, string type) =>
        claims.Where(c => c.Type == type).Select(c => c.Value);

    private static IReadOnlyList<string> Distinct(IEnumerable<string> values) =>
        [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.Ordinal)];

    private static bool TryExpand(IEnumerable<string> values, List<string> into)
    {
        foreach (var value in values)
        {
            if (!value.StartsWith('[')) into.Add(value);
            else if (!TryReadArray(value, into)) return false;
        }

        return true;
    }

    private static bool TryReadArray(string json, List<string> into)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var array = document.RootElement;
            if (!JsonText.IsWellFormed(array)) return false;
            if (array.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String)) return false;
            into.AddRange(array.EnumerateArray().Select(e => e.GetString()!));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
