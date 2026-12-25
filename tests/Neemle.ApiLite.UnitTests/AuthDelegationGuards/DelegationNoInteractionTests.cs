using Microsoft.AspNetCore.Authentication;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DelegationNoInteractionTests
{
    private readonly RecordingAuthenticationService recorder = new();
    private readonly FakeSchemeScripts scripts = new();

    [Theory(DisplayName = "[SEC][UC-031][SEC][UC-033] on a success, a failure or NoResult the provider only "
        + "authenticates: no challenge, sign-in, sign-out or forbid")]
    [InlineData("success", AuthResultKind.Authenticated)]
    [InlineData("failure", AuthResultKind.Failed)]
    [InlineData("noResult", AuthResultKind.Anonymous)]
    public async Task An_answer_starts_no_interaction(string answer, AuthResultKind kind)
    {
        scripts.On(Jwt, Answer(answer));

        var result = await Ask();

        Assert.Equal(kind, result.Kind);
        Assert.Null(result.ChallengeToSend);
        AssertOnlyAuthenticated();
    }

    [Fact(DisplayName = "[SEC][UC-031][SEC][UC-033] a throwing handler leaves the provider as its exception: no "
        + "challenge, sign-in, sign-out or forbid")]
    public async Task A_throw_starts_no_interaction()
    {
        scripts.On(Jwt, _ => throw new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(Ask);

        AssertOnlyAuthenticated();
    }

    [Fact(DisplayName = "[SEC][UC-031] stated limit: protocol validation is the host handler's and this fake handler "
        + "proves delegation only; an expired exp and a foreign iss it accepted are accepted")]
    public async Task Protocol_validation_is_the_handlers()
    {
        var result = await Claimed(("sub", User), ("exp", "1"), ("iss", "https://untrusted.example.com"));

        Assert.Equal(User, PrincipalOf(result).Subject);
    }

    private void AssertOnlyAuthenticated()
    {
        Assert.Equal((0, 0, 0, 0), recorder.Interactions);
        Assert.Equal(0, scripts.Challenges);
        Assert.Equal(1, recorder.Authentications);
    }

    private Task<AuthResult> Ask() => Authenticate(Provider(), recorder.AddTo(Services(scripts)));

    private static AuthenticateResult Answer(string answer) => answer switch
    {
        "success" => FakeSchemeScripts.Success(Jwt, ("sub", User)),
        "failure" => AuthenticateResult.Fail("rejected"),
        "noResult" => AuthenticateResult.NoResult(),
        _ => throw new ArgumentOutOfRangeException(nameof(answer), answer, "unknown answer"),
    };
}
