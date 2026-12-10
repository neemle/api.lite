using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The awaited step, and the marker of the surface it serves. MapApiLite puts one on every REST endpoint it maps (as a
// group filter and as endpoint metadata) and one on the MCP endpoint, each built once with the surface's provider list
// as it stood at start-up; nothing reads the live options or a URL afterwards. The step never writes a response: it only
// stashes the outcome, so every existing order of answers stays. It does nothing when the request's IAuthenticator is
// not the facade (a host's own authenticator) or when an outcome is already stashed (once per request).
internal sealed class AuthChainStep : IEndpointFilter
{
    private readonly TimeSpan bound;

    internal AuthChainStep(AuthSurface surface, IReadOnlyList<IAuthenticationProvider> providers, TimeSpan bound)
    {
        Surface = surface;
        Providers = providers;
        this.bound = bound;
    }

    internal AuthSurface Surface { get; }

    internal IReadOnlyList<IAuthenticationProvider> Providers { get; }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await RunAsync(context.HttpContext);
        return await next(context);
    }

    internal async Task RunAsync(HttpContext ctx)
    {
        if (ChainStash.Read(ctx) is not null || ctx.RequestServices.GetService<IAuthenticator>() is not ProviderChainAuthenticator)
            return;
        var time = ctx.RequestServices.GetRequiredService<TimeProvider>();
        ChainStash.Write(ctx, await ProviderWalk.RunAsync(ctx, Providers, bound, time));
    }
}
