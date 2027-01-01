using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite;

// The walk over the providers of one surface, in list order (decided SPEC-019 rule): Anonymous passes to the next
// provider; Authenticated, Challenge and Failed end the walk, so a credential one provider rejected is never offered to
// another. A provider that throws, faults, answers null or an undefined kind, outlives its bound or is cut off by an
// aborted request is Failed, never Anonymous. The bound is per provider and is measured by the TimeProvider alone.
internal static class ProviderWalk
{
    private static readonly object KeptAnswers = new();

    // Closes a header a provider is asked over, so that what it adds can be told from what it replaces.
    private const string Mark = "apilite-asked";

    // For a request that is walked more than once (a protocol's caller check): from here on a provider is asked once,
    // and a later walk reads the answer it gave. REST and MCP walk once and keep none.
    internal static void KeepAnswers(HttpContext ctx) =>
        ctx.Items.TryAdd(
            KeptAnswers,
            new Dictionary<IAuthenticationProvider, (ChainOutcome, bool, StringValues)>(
                ReferenceEqualityComparer.Instance));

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

    // A kept answer is given again as the provider gave it: the outcome, whose challenge is the provider's own and the
    // same in every list, and what it did to the WWW-Authenticate header, done again to the header of this walk. On an
    // aborted request it is Failed, as a provider asked then is.
    private static async Task<ChainOutcome> AskAsync(
        HttpContext ctx, IAuthenticationProvider provider, TimeSpan bound, TimeProvider time,
        ProviderChallenges? challenges)
    {
        if (!ctx.Items.TryGetValue(KeptAnswers, out var held)
            || held is not Dictionary<IAuthenticationProvider, (ChainOutcome, bool, StringValues)> kept)
        {
            return await CallAsync(ctx, provider, bound, time, challenges);
        }

        if (!kept.TryGetValue(provider, out var answer))
        {
            kept[provider] = answer = await ObserveAsync(ctx, provider, bound, time, challenges);
        }
        else if (ctx.RequestAborted.IsCancellationRequested)
        {
            return Broken(provider, challenges);
        }

        var (outcome, replaces, written) = answer;
        var headers = ctx.Response.Headers;
        headers.WWWAuthenticate = replaces ? written : StringValues.Concat(headers.WWWAuthenticate, written);
        return outcome;
    }

    // The provider's answer and what it did to the header: the values it added, or the header it left in place of the
    // one it found. It is asked over the header as it is, closed by Mark where there is one, and the header is then put
    // back. Over no header an added value and an assigned one look the same, and are taken as added.
    private static async Task<(ChainOutcome, bool, StringValues)> ObserveAsync(
        HttpContext ctx, IAuthenticationProvider provider, TimeSpan bound, TimeProvider time,
        ProviderChallenges? challenges)
    {
        var headers = ctx.Response.Headers;
        var before = headers.WWWAuthenticate;
        var shown = before.Count == 0 ? before : StringValues.Concat(before, Mark);
        headers.WWWAuthenticate = shown;
        var outcome = await CallAsync(ctx, provider, bound, time, challenges);
        var after = headers.WWWAuthenticate;
        headers.WWWAuthenticate = before;
        if (shown.Count == 0) return (outcome, false, after);
        // Compared as one text, so that a value joined on with a comma is an added one too.
        var (open, text) = (shown.ToString(), after.ToString());
        var added = (text + ",").StartsWith(open + ",", StringComparison.Ordinal);
        var written = added
            ? text[open.Length..].TrimStart(',')
            : text.Replace(Mark + ",", "", StringComparison.Ordinal).Replace(Mark, "", StringComparison.Ordinal)
                .Trim(',');
        return (outcome, !added, written.Length == 0 ? StringValues.Empty : new StringValues(written));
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
