using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatPrincipalTests
{
    private const string Token = "tok-1";

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] a valid token authenticates with the delegate's subject and scopes, "
        + "the provider's name as scheme and CredentialKind Pat")]
    public async Task A_valid_token_authenticates()
    {
        var result = await Bearing(PatLookups.Only(Token), Token);

        var principal = result.Principal!;
        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Equal(Subject, principal.Subject);
        Assert.Equal("pat", principal.Scheme);
        Assert.Equal(CredentialKind.Pat, principal.CredentialKind);
        Assert.Equal(["read", "write"], principal.Scopes);
        Assert.Empty(principal.Audiences);
        Assert.Empty(principal.Claims);
        Assert.Null(result.ChallengeToSend);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] the principal's scheme is the name the provider was given")]
    public async Task The_scheme_is_the_provider_name()
    {
        var result = await Bearing(PatLookups.Accepting(), Token, new PatOptions { Name = "tokens.v2" });

        Assert.Equal("tokens.v2", result.Principal!.Scheme);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] an unknown token is Failed and was looked up once, as presented")]
    public async Task An_unknown_token_is_failed()
    {
        var lookups = PatLookups.Only(Token);

        var result = await Bearing(lookups, "tok-2");

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Equal(["tok-2"], lookups.Tokens);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC9] the delegate's token id is the CredentialId with CredentialKind "
        + "Pat, and the token text is not")]
    public async Task The_token_id_is_the_credential_id()
    {
        var result = await Bearing(PatLookups.Accepting(), Sentinel);

        Assert.Equal(PatLookups.IdOf(Sentinel), result.Principal!.CredentialId);
        Assert.NotEqual(Sentinel, result.Principal.CredentialId);
        Assert.Equal(CredentialKind.Pat, result.Principal.CredentialKind);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC9] two tokens of one subject give two different CredentialIds")]
    public async Task Two_tokens_of_one_subject_have_two_ids()
    {
        var lookups = PatLookups.Accepting();

        var first = await Bearing(lookups, "tok-a");
        var second = await Bearing(lookups, "tok-b");

        Assert.Equal(first.Principal!.Subject, second.Principal!.Subject);
        Assert.NotEqual(first.Principal.CredentialId, second.Principal.CredentialId);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC9] a delegate that answers the token text as the token id is "
        + "Failed: the token is never a credential id")]
    public async Task A_token_id_equal_to_the_token_is_refused()
    {
        var lookups = PatLookups.Returning(token => new PatIdentity(Subject, token));

        var result = await Bearing(lookups, Token);

        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Null(result.Principal);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC4] an identity the principal cannot hold (a blank scope) is "
        + "Failed, never an anonymous or a half-built caller")]
    public async Task An_identity_the_principal_refuses_is_failed()
    {
        var lookups = PatLookups.Returning(_ => new PatIdentity(Subject, "tid-1") { Scopes = ["read", " "] });

        var result = await Bearing(lookups, Token);

        Assert.Equal(AuthResultKind.Failed, result.Kind);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC1] an identity without an expiry never expires")]
    public async Task No_expiry_is_no_limit()
    {
        var lookups = PatLookups.Returning(_ => new PatIdentity(Subject, "tid-1"));

        var result = await Bearing(lookups, Token);

        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        Assert.Empty(result.Principal!.Scopes);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-135 AC1] an identity is valid until its expiry: a tick before it "
        + "authenticates, at it and after it is Failed")]
    [InlineData(1, AuthResultKind.Authenticated)]
    [InlineData(0, AuthResultKind.Failed)]
    [InlineData(-1, AuthResultKind.Failed)]
    [InlineData(-86400, AuthResultKind.Failed)]
    public async Task The_expiry_is_enforced(long ticksAhead, AuthResultKind expected)
    {
        var time = new ManualTimeProvider();
        var expiry = time.GetUtcNow().AddTicks(ticksAhead);
        var lookups = PatLookups.Returning(_ => new PatIdentity(Subject, "tid-1") { ExpiresAt = expiry });
        var context = Context(time);
        context.Request.Headers.Authorization = "Bearer " + Token;

        var result = await Present(Provider(lookups), context);

        Assert.Equal(expected, result.Kind);
    }
}
