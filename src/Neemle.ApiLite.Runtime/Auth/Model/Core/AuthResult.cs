namespace Neemle.ApiLite;

public sealed class AuthResult
{
    private static readonly AuthResult AnonymousResult = new(AuthResultKind.Anonymous, null, null);
    private static readonly AuthResult FailedResult = new(AuthResultKind.Failed, null, null);

    private AuthResult(AuthResultKind kind, AuthPrincipal? principal, AuthChallenge? challenge)
    {
        Kind = kind;
        Principal = principal;
        ChallengeToSend = challenge;
    }

    public AuthResultKind Kind { get; }

    public AuthPrincipal? Principal { get; }

    public AuthChallenge? ChallengeToSend { get; }

    public bool IsTerminal => Kind != AuthResultKind.Anonymous;

    public static AuthResult Authenticated(AuthPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return new AuthResult(AuthResultKind.Authenticated, principal, null);
    }

    public static AuthResult Anonymous() => AnonymousResult;

    public static AuthResult Challenge(AuthChallenge challenge)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        return new AuthResult(AuthResultKind.Challenge, null, challenge);
    }

    public static AuthResult Failed() => FailedResult;

    internal static AuthResult OfUndefinedKind(int value)
    {
        var kind = (AuthResultKind)value;
        if (Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        return new AuthResult(kind, null, null);
    }
}
