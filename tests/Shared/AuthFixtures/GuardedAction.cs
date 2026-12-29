using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class GuardedAction
{
    // What EndpointEmit writes for an [Authorize] action before the action runs: the user the IAuthenticator names, or
    // no user once Unauthorized() has been answered.
    internal static async Task<string?> Authenticate(HttpContext ctx)
    {
        var user = ctx.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(ctx);
        if (user is null) await ApiHelpers.Unauthorized().ExecuteAsync(ctx);
        return user;
    }
}
