using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The one place the outcome of the provider chain lives for a request: HttpContext.Items, under a key no string can
// equal. The step writes it, the synchronous facade and the 401 writer read it.
internal static class ChainStash
{
    private static readonly object Key = new();

    internal static ChainOutcome? Read(HttpContext ctx) => ctx.Items.TryGetValue(Key, out var stored) ? stored as ChainOutcome : null;

    internal static void Write(HttpContext ctx, ChainOutcome outcome) => ctx.Items[Key] = outcome;

    internal static AuthChallenge? ChallengeOf(HttpContext ctx) =>
        Read(ctx) is { } outcome
        && (outcome.Verdict == ChainVerdict.Challenge || ctx.Response.Headers.WWWAuthenticate.Count == 0)
            ? outcome.Challenge
            : null;
}
