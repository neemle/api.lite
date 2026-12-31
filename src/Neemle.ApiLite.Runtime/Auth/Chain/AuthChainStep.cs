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
    internal Task RunAsync(HttpContext ctx) =>
        RunAsync(ctx, ctx.GetEndpoint()?.Metadata.GetMetadata<AuthorizeAttribute>()?.Scheme);

    // The same step for a caller that says the action's list itself: a protocol, whose one endpoint serves many
    // operations.
    internal async Task RunAsync(HttpContext ctx, string? allowed)
    {
        var (listed, challenges) = Listed(allowed);
        if (ChainStash.Read(ctx) is null && Enter(ctx))
        {
            ChainStash.Write(ctx, await WalkAsync(ctx, listed, challenges));
        }

        if (allowed is not null && ChainStash.Read(ctx) is { } stored)
        {
            ChainStash.Write(ctx, Judged(stored, allowed, challenges));
        }
    }

    // What RunAsync would decide for this list, asked before the operation is known: null when the caller is accepted,
    // else the outcome to refuse with. No outcome is stored and the request keeps its own services.
    internal async Task<ChainOutcome?> RefusalAsync(HttpContext ctx, string? allowed)
    {
        var (listed, challenges) = Listed(allowed);
        var services = ctx.RequestServices;
        try
        {
            var stored = ChainStash.Read(ctx);
            if (stored is null && !Enter(ctx)) return HostAccepts(ctx, allowed) ? null : ChainOutcome.Failed;
            var outcome = Judged(stored ?? await WalkAsync(ctx, listed, challenges), allowed, challenges);
            return outcome.Verdict == ChainVerdict.Authenticated ? null : outcome;
        }
        finally
        {
            ctx.RequestServices = services;
        }
    }

    // A refusal before the operation is known: stored as REST stores one, with the facade in force as after REST's
    // step, so that nothing asked later can name a caller.
    internal void Refuse(HttpContext ctx, ChainOutcome refusal)
    {
        Enter(ctx);
        ChainStash.Write(ctx, refusal);
    }

    // Whether a host with no Auth configuration can serve a list at all: its one provider is named "bearer".
    internal static bool HostMayServe(string? allowed) =>
        allowed is null || SchemeList.Permits(allowed, LegacyAuthenticatorHolder.Scheme);

    // False where the step asks no provider: no IAuthenticator, or a host with no Auth configuration, whose own
    // authenticator the facade asks later. A host's authenticator is held once for the request.
    private bool Enter(HttpContext ctx)
    {
        var services = ctx.RequestServices;
        if (services is LegacyRequestServices) return false;
        var current = services.GetService<IAuthenticator>();
        if (current is null) return false;
        if (current is ProviderChainAuthenticator) return true;
        if (LegacyAuthenticatorHolder.Of(ctx) is null) LegacyAuthenticatorHolder.Attach(ctx, services);
        ctx.RequestServices = new LegacyRequestServices(services, facade);
        return walksAlongsideHost;
    }

    private Task<ChainOutcome> WalkAsync(
        HttpContext ctx, IReadOnlyList<IAuthenticationProvider> providers, ProviderChallenges challenges) =>
        ProviderWalk.RunAsync(
            ctx, providers, bound, ctx.RequestServices.GetRequiredService<TimeProvider>(), challenges);

    private (IReadOnlyList<IAuthenticationProvider> Providers, ProviderChallenges Challenges) Listed(string? allowed) =>
        allowed is null ? (Providers, Challenges) : ImmutableInterlocked.GetOrAdd(ref restrictions, allowed, Restrict);

    private (IAuthenticationProvider[] Providers, ProviderChallenges Challenges) Restrict(string allowed)
    {
        IAuthenticationProvider[] listed = [.. Providers.Where(p => SchemeList.Permits(allowed, p.Name))];
        return (listed, new ProviderChallenges(listed));
    }

    private static bool HostAccepts(HttpContext ctx, string? allowed) =>
        HostMayServe(allowed) && LegacyAuthenticatorHolder.Of(ctx)?.Authenticate(ctx) is not null;

    // A principal that names a provider outside the list is no caller of the action.
    private static ChainOutcome Judged(ChainOutcome outcome, string? allowed, ProviderChallenges challenges) =>
        allowed is not null && outcome.Principal is { } principal && !SchemeList.Permits(allowed, principal.Scheme)
            ? ChainOutcome.Failed.With(challenges.Missing())
            : outcome;
}
