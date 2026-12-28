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
            .. auth.Surfaces.Where(s => s.Surface != AuthSurface.WebSocket).SelectMany(s => Unknown(s, schemes)),
        ];
    }

    private static IEnumerable<string> Unknown(AuthSurfaceProviders providers, IAuthenticationSchemeProvider? schemes) =>
        providers.Checked.Select(e => e.Provider).OfType<AspNetAuthenticationProvider>()
            .Where(p => schemes?.GetSchemeAsync(p.SchemeName).GetAwaiter().GetResult() is null)
            .Select(p => $"Auth.{providers.Surface} has a provider named '{p.Name}' for the ASP.NET authentication scheme "
                + $"'{p.SchemeName}', which is not registered; register its handler through AddAuthentication().");
}
