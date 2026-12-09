using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class AuthModelCoreIntegrationTests
{
    [Fact(DisplayName = "[UC-029] a principal, a challenge and the four results are built and rendered directly")]
    public void The_model_is_built_and_rendered_directly()
    {
        var principal = new AuthPrincipal("user-1", "pat", CredentialKind.Pat)
        {
            CredentialId = "id-1",
            Scopes = ["read", "write", "admin"],
            Audiences = ["https://api.example/mcp"],
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["role"] = ["a", "b", "c"] },
        };
        var challenge = new AuthChallenge("Bearer")
        {
            ResourceMetadata = "https://api.example/.well-known/oauth-protected-resource",
            Scope = "read write",
        };

        Assert.Equal(
            "Bearer resource_metadata=\"https://api.example/.well-known/oauth-protected-resource\", "
            + "scope=\"read write\"",
            challenge.Render());
        Assert.Equal(["read", "write", "admin"], principal.Scopes);
        Assert.Equal(["a", "b", "c"], principal.Claims["role"]);
        Assert.Same(principal, AuthResult.Authenticated(principal).Principal);
        Assert.Same(challenge, AuthResult.Challenge(challenge).ChallengeToSend);
        Assert.False(AuthResult.Anonymous().IsTerminal);
        Assert.True(AuthResult.Failed().IsTerminal);
        Assert.True(AuthResult.OfUndefinedKind(0).IsTerminal);
        Assert.Throws<ArgumentOutOfRangeException>(() => AuthResult.OfUndefinedKind(1));
    }

    [Fact(DisplayName = "[SEC][UC-033] a parameter that could split or close the challenge header is refused")]
    public void A_header_splitting_parameter_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new AuthChallenge("Bearer") { Realm = "a\r\nSet-Cookie: x=y" });
        Assert.Throws<ArgumentException>(() => new AuthChallenge("Bearer") { Scope = "a\"b" });
        Assert.Throws<ArgumentException>(() => new AuthChallenge("Bearer\r\n"));
        var plain = new AuthChallenge("Bearer") { Error = "invalid_token" };
        Assert.Equal("Bearer error=\"invalid_token\"", plain.Render());
    }

    [Fact(DisplayName = "[UC-029] a principal and its lists are private copies of what the caller passed")]
    public void The_principal_holds_private_copies()
    {
        var scopes = new List<string> { "a", "b", "c" };
        var principal = new AuthPrincipal("user-1", "s", CredentialKind.Session) { Scopes = scopes };

        scopes[1] = "changed";
        scopes.Add("d");

        Assert.Equal(["a", "b", "c"], principal.Scopes);
        Assert.Throws<ArgumentException>(() => new AuthPrincipal(" ", "s", CredentialKind.Session));
    }
}
