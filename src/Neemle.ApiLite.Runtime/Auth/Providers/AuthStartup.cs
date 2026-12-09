namespace Neemle.ApiLite;

internal static class AuthStartup
{
    internal static IReadOnlyList<string> Refusals(
        ApiLiteAuthOptions auth, IReadOnlyList<ApiLiteModule> modules, IReadOnlyList<ApiLiteMcpHostRegistration> hosts) =>
    [
        .. Refusals(AuthSurface.Rest, auth.Rest, "actions",
            modules.OrderBy(m => m.Assembly, StringComparer.Ordinal).SelectMany(m => m.Requires)),
        .. Refusals(AuthSurface.Mcp, auth.Mcp, "tools",
            hosts.OrderBy(h => h.Assembly, StringComparer.Ordinal).SelectMany(h => h.Requires ?? [])),
    ];

    internal static AuthSurface? Alternative(ApiLiteRequirement requirement, AuthSurface surface) =>
        requirement.OrProviderOn is { } declared
            ? declared == surface ? surface : null
            : requirement.Service == typeof(IAuthenticator) ? surface : null;

    private static IEnumerable<string> Refusals(
        AuthSurface surface, AuthSurfaceProviders providers, string noun, IEnumerable<ApiLiteRequirement> requirements)
    {
        var names = providers.Providers.Select(p => p.Name).ToArray();
        foreach (var name in names.Where(n => !ProviderName.IsValid(n)))
        {
            yield return $"Auth.{surface} has a provider named '{name}', which is not an OpenAPI component name "
                + "(letters, digits, '.', '_' and '-').";
        }

        foreach (var group in names.Where(ProviderName.IsValid).GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            yield return $"Auth.{surface} has more than one provider named '{group.Key}'.";
        }

        if (providers.State != AuthSurfaceState.ExplicitlyNone)
        {
            yield break;
        }

        var sites = ProtectedSites.Of(requirements);
        if (sites.Count > 0)
        {
            yield return $"Auth.{surface} has no provider but {sites.Count} protected {noun} need a caller: {sites.List}.";
        }
    }
}
