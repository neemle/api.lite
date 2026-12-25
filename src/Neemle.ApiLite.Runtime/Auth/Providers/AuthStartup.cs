namespace Neemle.ApiLite;

internal static class AuthStartup
{
    internal static IReadOnlyList<string> Refusals(
        ApiLiteAuthOptions auth, IReadOnlyList<ApiLiteModule> modules, IReadOnlyList<ApiLiteMcpHostRegistration> hosts) =>
    [
        .. TimeoutRefusals(auth),
        .. Refusals(AuthSurface.Rest, auth.Rest, "actions",
            modules.OrderBy(m => m.Assembly, StringComparer.Ordinal).SelectMany(m => m.Requires)),
        .. Refusals(AuthSurface.Mcp, auth.Mcp, "tools",
            hosts.OrderBy(h => h.Assembly, StringComparer.Ordinal).SelectMany(h => h.Requires ?? [])),
        .. SchemeRefusals(auth, AuthSurface.Rest,
            modules.OrderBy(m => m.Assembly, StringComparer.Ordinal).SelectMany(m => m.Requires)),
        .. SchemeRefusals(auth, AuthSurface.Mcp,
            hosts.OrderBy(h => h.Assembly, StringComparer.Ordinal).SelectMany(h => h.Requires ?? [])),
    ];

    // The providers an action restricts its caller to, against what the surfaces register: every element is a provider
    // name, every name is registered on some surface, and the action's surface has at least one of them.
    private static IEnumerable<string> SchemeRefusals(
        ApiLiteAuthOptions auth, AuthSurface surface, IEnumerable<ApiLiteRequirement> requirements)
    {
        var here = NamesOn(auth, surface);
        string[] anywhere = [.. NamesOn(auth, AuthSurface.Rest), .. NamesOn(auth, AuthSurface.Mcp)];
        foreach (var requirement in requirements)
        {
            if (requirement.Schemes is not { } list) continue;
            var site = $"Auth.{surface}: {requirement.NeededBy} declares [Authorize(Scheme = \"{list}\")]";
            var names = SchemeList.Names(list);
            var invalid = names.Where(n => !ProviderName.IsValid(n)).ToArray();
            foreach (var element in invalid)
            {
                yield return $"{site}; the element '{element}' is not a provider name "
                    + "(letters, digits, '.', '_' and '-', with no space).";
            }

            if (invalid.Length > 0) continue;
            foreach (var name in names.Where(n => !anywhere.Contains(n, StringComparer.Ordinal)))
            {
                yield return $"{site}; '{name}' is a provider of neither Auth.Rest nor Auth.Mcp.";
            }

            if (!names.Any(n => here.Contains(n, StringComparer.Ordinal)))
            {
                yield return $"{site}; none of these names is a provider of Auth.{surface}.";
            }
        }
    }

    // A host with no Auth configuration has one provider: its registered authenticator, as "bearer".
    private static string[] NamesOn(ApiLiteAuthOptions auth, AuthSurface surface) =>
        auth.LegacyApplies
            ? [LegacyAuthenticatorHolder.Scheme]
            : [.. auth.On(surface).Providers.Select(p => p.Name)];

    internal static AuthSurface? Alternative(ApiLiteRequirement requirement, AuthSurface surface) =>
        requirement.OrProviderOn is { } declared
            ? declared == surface ? surface : null
            : requirement.Service == typeof(IAuthenticator) ? surface : null;

    // The limit of the timer the chain starts per provider call (CancellationTokenSource(TimeSpan, TimeProvider)): a
    // larger bound would throw at request time, on the authentication path.
    internal static readonly TimeSpan MaxProviderTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1L);

    private static IEnumerable<string> TimeoutRefusals(ApiLiteAuthOptions auth)
    {
        if (auth.ProviderTimeout <= TimeSpan.Zero)
        {
            yield return $"Auth.ProviderTimeout must be greater than zero; it is {auth.ProviderTimeout}.";
        }

        if (auth.ProviderTimeout > MaxProviderTimeout)
        {
            yield return $"Auth.ProviderTimeout must be at most {MaxProviderTimeout}; it is {auth.ProviderTimeout}.";
        }
    }

    private static IEnumerable<string> Refusals(
        AuthSurface surface, AuthSurfaceProviders providers, string noun, IEnumerable<ApiLiteRequirement> requirements)
    {
        var names = providers.Entries.Select(e => e.Provider.Name).ToArray();
        foreach (var name in names.Where(n => !ProviderName.IsValid(n)))
        {
            yield return $"Auth.{surface} has a provider named '{name}', which is not an OpenAPI component name "
                + "(letters, digits, '.', '_' and '-').";
        }

        foreach (var group in names.Where(ProviderName.IsValid).GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            yield return $"Auth.{surface} has more than one provider named '{group.Key}'.";
        }

        if (surface != AuthSurface.Mcp)
        {
            foreach (var entry in providers.Entries.Where(e => e.IsResourceServer))
            {
                yield return $"Auth.{surface} has a provider named '{entry.Provider.Name}' marked AsResourceServer(); "
                    + "only a provider on Auth.Mcp can be an MCP resource server.";
            }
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
