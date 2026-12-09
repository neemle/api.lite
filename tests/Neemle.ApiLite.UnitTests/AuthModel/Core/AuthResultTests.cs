using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthResultTests
{
    private static readonly AuthPrincipal Principal = new("user-1", "bearer", CredentialKind.Bearer);
    private static readonly AuthChallenge Challenge = new("Bearer") { Error = "invalid_token" };

    [Fact(DisplayName = "[UC-029] Authenticated carries the principal and nothing else")]
    public void Authenticated_carries_the_principal()
    {
        var result = AuthResult.Authenticated(Principal);

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Same(Principal, result.Principal);
        Assert.Null(result.ChallengeToSend);
    }

    [Fact(DisplayName = "[UC-029] Anonymous carries neither a principal nor a challenge")]
    public void Anonymous_carries_nothing()
    {
        var result = AuthResult.Anonymous();

        Assert.Equal(AuthResultKind.Anonymous, result.Kind);
        Assert.Null(result.Principal);
        Assert.Null(result.ChallengeToSend);
    }

    [Fact(DisplayName = "[UC-029] Challenge carries the challenge and no principal")]
    public void Challenge_carries_the_challenge()
    {
        var result = AuthResult.Challenge(Challenge);

        Assert.Equal(AuthResultKind.Challenge, result.Kind);
        Assert.Same(Challenge, result.ChallengeToSend);
        Assert.Null(result.Principal);
    }

    [Fact(DisplayName = "[UC-029] Failed carries neither a principal nor a challenge")]
    public void Failed_carries_nothing()
    {
        var result = AuthResult.Failed();

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Null(result.Principal);
        Assert.Null(result.ChallengeToSend);
    }

    [Fact(DisplayName = "[UC-029] a principal or a challenge that is null is refused")]
    public void A_null_principal_or_challenge_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => AuthResult.Authenticated(null!));
        Assert.Throws<ArgumentNullException>(() => AuthResult.Challenge(null!));
    }

    [Fact(DisplayName = "[UC-029] Challenge and Failed are terminal, Anonymous passes through")]
    public void Terminal_and_pass_through_rows()
    {
        Assert.True(AuthResult.Challenge(Challenge).IsTerminal);
        Assert.True(AuthResult.Failed().IsTerminal);
        Assert.False(AuthResult.Anonymous().IsTerminal);
        Assert.True(AuthResult.Authenticated(Principal).IsTerminal);
    }

    [Fact(DisplayName = "[UC-029] AuthResult is sealed and has no public constructor")]
    public void The_type_is_closed()
    {
        var type = typeof(AuthResult);

        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Single(type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.All(type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance), c => Assert.True(c.IsPrivate));
    }

    [Fact(DisplayName = "[UC-029] the public static factories are the four named ones and each builds its own kind")]
    public void The_public_factories_are_the_four_named_ones()
    {
        var factories = typeof(AuthResult).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(AuthResult))
            .Select(m => m.Name)
            .Order()
            .ToArray();

        Assert.Equal(["Anonymous", "Authenticated", "Challenge", "Failed"], factories);
    }

    [Theory(DisplayName = "[UC-029] the test hook builds an undefined kind, and it is terminal")]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(99)]
    [InlineData(-1)]
    public void The_hook_builds_an_undefined_kind(int value)
    {
        var result = AuthResult.OfUndefinedKind(value);

        Assert.False(Enum.IsDefined(result.Kind));
        Assert.Equal(value, (int)result.Kind);
        Assert.Null(result.Principal);
        Assert.Null(result.ChallengeToSend);
        Assert.True(result.IsTerminal);
    }

    [Theory(DisplayName = "[UC-029] the test hook refuses a kind the enum defines")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_hook_refuses_a_defined_kind(int value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AuthResult.OfUndefinedKind(value));
    }

    [Fact(DisplayName = "[UC-029] the test hook is internal, not public")]
    public void The_hook_is_internal()
    {
        var hook = typeof(AuthResult).GetMethod("OfUndefinedKind", BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(hook);
        Assert.True(hook.IsAssembly);
        Assert.Null(typeof(AuthResult).GetMethod("OfUndefinedKind", BindingFlags.Public | BindingFlags.Static));
    }

    [Fact(DisplayName = "[UC-029] the four kinds are the closed set")]
    public void The_kinds_are_a_closed_set()
    {
        Assert.Equal(
            ["Authenticated", "Anonymous", "Challenge", "Failed"],
            Enum.GetNames<AuthResultKind>());
    }
}
