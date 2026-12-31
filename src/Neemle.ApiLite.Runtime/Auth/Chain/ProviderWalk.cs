using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The walk over the providers of one surface, in list order (decided SPEC-019 rule): Anonymous passes to the next
// provider; Authenticated, Challenge and Failed end the walk, so a credential one provider rejected is never offered to
// another. A provider that throws, faults, answers null or an undefined kind, outlives its bound or is cut off by an
// aborted request is Failed, never Anonymous. The bound is per provider and is measured by the TimeProvider alone.
internal static class ProviderWalk
{
    private static readonly object KeptAnswers = new();

    // For a request that is walked more than once (a protocol's caller check): from here on a provider is asked once,
    // and a later walk reads the answer it gave. REST and MCP walk once and keep none.
    internal static void KeepAnswers(HttpContext ctx) =>
        ctx.Items.TryAdd(
            KeptAnswers, new Dictionary<IAuthenticationProvider, ChainOutcome>(ReferenceEqualityComparer.Instance));

    internal static async Task<ChainOutcome> RunAsync(
        HttpContext ctx, IReadOnlyList<IAuthenticationProvider> providers, TimeSpan bound, TimeProvider time,
        ProviderChallenges? challenges = null)
    {
        foreach (var provider in providers)
        {
            var outcome = await AskAsync(ctx, provider, bound, time, challenges);
            if (outcome.Verdict != ChainVerdict.Anonymous) return outcome;
        }

        return ChainOutcome.Anonymous.With(challenges?.Missing());
    }

    // A kept answer carries the challenge it was given with, which is the provider's own and the same in every list.
    private static async Task<ChainOutcome> AskAsync(
        HttpContext ctx, IAuthenticationProvider provider, TimeSpan bound, TimeProvider time,
        ProviderChallenges? challenges)
    {
        var kept = ctx.Items.TryGetValue(KeptAnswers, out var held)
            ? held as Dictionary<IAuthenticationProvider, ChainOutcome>
            : null;
        if (kept is not null && kept.TryGetValue(provider, out var answered)) return answered;
        var outcome = await CallAsync(ctx, provider, bound, time, challenges);
        if (kept is not null) kept[provider] = outcome;
        return outcome;
    }

    private static async Task<ChainOutcome> CallAsync(
        HttpContext ctx, IAuthenticationProvider provider, TimeSpan bound, TimeProvider time,
        ProviderChallenges? challenges)
    {
        var started = time.GetTimestamp();
        using var expiry = new CancellationTokenSource(bound, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(expiry.Token, ctx.RequestAborted);
        Task<AuthResult>? pending = null;
        try
        {
            pending = provider.AuthenticateAsync(ctx, linked.Token);
            var result = await pending.WaitAsync(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            return time.GetElapsedTime(started) < bound
                ? Classify(result, provider, challenges)
                : Broken(provider, challenges);
        }
        catch (Exception)
        {
            if (pending is not null) _ = Observe(pending);
            return Broken(provider, challenges);
        }
    }

    private static ChainOutcome Classify(
        AuthResult? result, IAuthenticationProvider provider, ProviderChallenges? challenges) => result?.Kind switch
    {
        AuthResultKind.Authenticated => ChainOutcome.Authenticated(result.Principal!),
        AuthResultKind.Anonymous => ChainOutcome.Anonymous,
        AuthResultKind.Challenge => ChainOutcome.Challenged(result.ChallengeToSend!),
        AuthResultKind.Failed => ChainOutcome.Failed.With(challenges?.Rejected(provider)),
        _ => Broken(provider, challenges),
    };

    private static ChainOutcome Broken(IAuthenticationProvider provider, ProviderChallenges? challenges) =>
        ChainOutcome.Failed.With(challenges?.Broken(provider));

    // A provider that was given up on may still finish, or fail, later. Awaiting it here reads its exception, so a late
    // failure is not left unobserved, and its late result goes nowhere.
    private static async Task Observe(Task late)
    {
        try
        {
            await late;
        }
        catch (Exception)
        {
            // Given up on already: the request was answered without it.
        }
    }
}
