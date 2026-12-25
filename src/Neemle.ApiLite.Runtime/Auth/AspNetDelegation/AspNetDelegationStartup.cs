using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class AspNetDelegationStartup
{
    internal static IReadOnlyList<string> Refusals(
        ApiLiteAuthOptions auth, IServiceProvider services, IReadOnlyList<string> found)
    {
        var schemes = services.GetService<IAuthenticationSchemeProvider>();
        return
        [
            .. found,
            .. Unknown(auth.Rest, AuthSurface.Rest, schemes),
            .. Unknown(auth.Mcp, AuthSurface.Mcp, schemes),
        ];
    }

    private static IEnumerable<string> Unknown(
        AuthSurfaceProviders providers, AuthSurface surface, IAuthenticationSchemeProvider? schemes) =>
        providers.Providers.OfType<AspNetAuthenticationProvider>()
            .Where(p => schemes?.GetSchemeAsync(p.SchemeName).GetAwaiter().GetResult() is null)
            .Select(p => $"Auth.{surface} has a provider named '{p.Name}' for the ASP.NET authentication scheme "
                + $"'{p.SchemeName}', which is not registered; register its handler through AddAuthentication().");
}
