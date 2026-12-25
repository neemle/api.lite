namespace Neemle.ApiLite;

internal enum ChainVerdict
{
    Anonymous,
    Authenticated,
    Challenge,
    Failed,
}

// What the provider chain decided for one request. It holds the principal or the challenge to send and
// nothing else: no exception, no message and no credential ever reaches it.
internal sealed class ChainOutcome
{
    internal static readonly ChainOutcome Anonymous = new(ChainVerdict.Anonymous, null, null);
    internal static readonly ChainOutcome Failed = new(ChainVerdict.Failed, null, null);

    private ChainOutcome(ChainVerdict verdict, AuthPrincipal? principal, AuthChallenge? challenge)
    {
        Verdict = verdict;
        Principal = principal;
        Challenge = challenge;
    }

    internal ChainVerdict Verdict { get; }

    internal AuthPrincipal? Principal { get; }

    internal AuthChallenge? Challenge { get; }

    internal static ChainOutcome Authenticated(AuthPrincipal principal) => new(ChainVerdict.Authenticated, principal, null);

    internal static ChainOutcome Challenged(AuthChallenge challenge) => new(ChainVerdict.Challenge, null, challenge);

    internal static ChainOutcome AnonymousWith(AuthChallenge? challenge) =>
        challenge is null ? Anonymous : new(ChainVerdict.Anonymous, null, challenge);

    internal static ChainOutcome FailedWith(AuthChallenge? challenge) =>
        challenge is null ? Failed : new(ChainVerdict.Failed, null, challenge);
}
