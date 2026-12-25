using System.Collections.Immutable;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// The awaited step, and the marker of the surface it serves. MapApiLite puts one on every REST endpoint it maps (as a
// group filter and as endpoint metadata) and one on the MCP endpoint, each built once with the surface's provider list
// as it stood at start-up; nothing reads the live options or a URL afterwards. The step never writes a response: it only
// stashes the outcome, so every existing order of answers stays. It does nothing when an outcome is already stashed (once
// per request).
//
// When the request's IAuthenticator is a host's own (registered before or after AddApiLite), the step swaps the
// request's services for a decorator that answers the facade for IAuthenticator, after attaching the host's authenticator
// to the request as a holder. Then, for a host with no Auth configuration (UC-034, walksAlongsideHost false) it walks
// nothing: the facade asks the holder lazily, so a public action asks no one and a throw propagates; for a configured
// host it walks the surface's providers, which reach the host's authenticator only through UseRegisteredAuthenticator.
internal sealed class AuthChainStep : IEndpointFilter
{
    private readonly TimeSpan bound;
    private readonly bool walksAlongsideHost;
    private readonly ProviderChainAuthenticator facade = new();
    // The walk of one [Authorize(Scheme = ...)] list: its providers, in surface order, and their challenges.
    private ImmutableDictionary<string, (IAuthenticationProvider[] Providers, ProviderChallenges Challenges)>
        restrictions = ImmutableDictionary.Create<string, (IAuthenticationProvider[], ProviderChallenges)>(
            StringComparer.Ordinal);

    internal AuthChainStep(
        AuthSurface surface, IReadOnlyList<IAuthenticationProvider> providers, TimeSpan bound, bool walksAlongsideHost = false)
    {
        Surface = surface;
        Providers = providers;
        this.bound = bound;
        this.walksAlongsideHost = walksAlongsideHost;
        Challenges = new ProviderChallenges(providers);
    }

    internal AuthSurface Surface { get; }

    internal IReadOnlyList<IAuthenticationProvider> Providers { get; }

    internal ProviderChallenges Challenges { get; init; }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await RunAsync(context.HttpContext);
        return await next(context);
    }

    // An endpoint that restricts its caller ([Authorize(Scheme = ...)], written as endpoint metadata by the generated
    // code) is walked over the listed providers only, challenges with theirs, and refuses a principal that names
    // another provider, one stashed before included.
    internal async Task RunAsync(HttpContext ctx)
    {
        var allowed = ctx.GetEndpoint()?.Metadata.GetMetadata<AuthorizeAttribute>()?.Scheme;
        if (allowed is null)
        {
            await WalkAsync(ctx, Providers, Challenges);
            return;
        }

        var (listed, challenges) = ImmutableInterlocked.GetOrAdd(ref restrictions, allowed, Restrict);
        await WalkAsync(ctx, listed, challenges);
        Enforce(ctx, allowed, challenges);
    }

    private async Task WalkAsync(
        HttpContext ctx, IReadOnlyList<IAuthenticationProvider> providers, ProviderChallenges challenges)
    {
        var services = ctx.RequestServices;
        if (services is LegacyRequestServices || ChainStash.Read(ctx) is not null) return;
        var current = services.GetService<IAuthenticator>();
        if (current is null) return;
        if (current is not ProviderChainAuthenticator)
        {
            LegacyAuthenticatorHolder.Attach(ctx, services);
            ctx.RequestServices = new LegacyRequestServices(services, facade);
            if (!walksAlongsideHost) return;
        }

        var time = ctx.RequestServices.GetRequiredService<TimeProvider>();
        ChainStash.Write(ctx, await ProviderWalk.RunAsync(ctx, providers, bound, time, challenges));
    }

    private (IAuthenticationProvider[] Providers, ProviderChallenges Challenges) Restrict(string allowed)
    {
        IAuthenticationProvider[] listed = [.. Providers.Where(p => SchemeList.Permits(allowed, p.Name))];
        return (listed, new ProviderChallenges(listed));
    }

    private static void Enforce(HttpContext ctx, string allowed, ProviderChallenges challenges)
    {
        if (ChainStash.Read(ctx) is { Principal: { } principal } && !SchemeList.Permits(allowed, principal.Scheme))
            ChainStash.Write(ctx, ChainOutcome.Failed.With(challenges.Missing()));
    }
}
