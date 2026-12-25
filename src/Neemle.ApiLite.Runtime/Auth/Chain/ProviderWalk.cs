using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The walk over the providers of one surface, in list order (decided SPEC-019 rule): Anonymous passes to the next
// provider; Authenticated, Challenge and Failed end the walk, so a credential one provider rejected is never offered to
// another. A provider that throws, faults, answers null or an undefined kind, outlives its bound or is cut off by an
// aborted request is Failed, never Anonymous. The bound is per provider and is measured by the TimeProvider alone.
internal static class ProviderWalk
{
    internal static async Task<ChainOutcome> RunAsync(
        HttpContext ctx, IReadOnlyList<IAuthenticationProvider> providers, TimeSpan bound, TimeProvider time)
    {
        foreach (var provider in providers)
        {
            var outcome = await CallAsync(ctx, provider, bound, time);
            if (outcome.Verdict != ChainVerdict.Anonymous) return outcome;
        }

        return ChainOutcome.Anonymous;
    }

    private static async Task<ChainOutcome> CallAsync(
        HttpContext ctx, IAuthenticationProvider provider, TimeSpan bound, TimeProvider time)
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
            return time.GetElapsedTime(started) < bound ? Classify(result) : ChainOutcome.Failed;
        }
        catch (Exception)
        {
            if (pending is not null) _ = Observe(pending);
            return ChainOutcome.Failed;
        }
    }

    private static ChainOutcome Classify(AuthResult? result) => result?.Kind switch
    {
        AuthResultKind.Authenticated => ChainOutcome.Authenticated(result.Principal!),
        AuthResultKind.Anonymous => ChainOutcome.Anonymous,
        AuthResultKind.Challenge => ChainOutcome.Challenged(result.ChallengeToSend!),
        _ => ChainOutcome.Failed,
    };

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
