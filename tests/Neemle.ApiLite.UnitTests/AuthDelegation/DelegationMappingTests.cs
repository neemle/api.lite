using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DelegationMappingTests
{
    private const string Named = ClaimTypes.NameIdentifier;

    public static TheoryData<string?, string[], string> Subjects => new()
    {
        { null, [Named, "n-1", "sub", "s-1"], "n-1" },
        { null, ["sub", "s-1", Named, "n-1"], "n-1" },
        { null, ["sub", "s-1"], "s-1" },
        { null, ["sub", "s-1", "sub", "s-2"], "s-1" },
        { null, [Named, "n-1", Named, ""], "n-1" },
        { "uid", [Named, "n-1", "sub", "s-1", "uid", "u-1"], "u-1" },
        { "uid", ["uid", "u-1", "uid", "u-2"], "u-1" },
        { "sub", [Named, "n-1", "sub", "s-1"], "s-1" },
        { null, ["sub", "alice@example.com"], "alice@example.com" },
        { null, ["sub", " padded "], " padded " },
    };

    public static TheoryData<string?, string[]> NoSubjects => new()
    {
        { null, [] },
        { null, ["scope", "read"] },
        { null, ["sub", ""] },
        { null, ["sub", "   "] },
        { null, [Named, "", "sub", "s-1"] },
        { null, [Named, " \t", "sub", "s-1"] },
        { null, ["SUB", "s-1"] },
        { "uid", [Named, "n-1", "sub", "s-1"] },
        { "uid", ["uid", " ", "sub", "s-1"] },
        { "uid", ["UID", "u-1"] },
    };

    [Theory(DisplayName = "[SEC][UC-031] the subject is the first NameIdentifier, else the first sub, or the first of "
        + "the configured claim; it is mapped unchanged")]
    [MemberData(nameof(Subjects))]
    public async Task The_subject_claim_decides(string? configured, string[] claims, string subject)
    {
        var options = new AspNetDelegationOptions { SubjectClaim = configured };

        var result = await Answered(FakeSchemeScripts.Success(Jwt, Pairs(claims)), options);

        Assert.Equal(subject, PrincipalOf(result).Subject);
    }

    [Theory(DisplayName = "[SEC][UC-031] a principal with no subject claim, or an empty or blank one, is Failed and "
        + "not anonymous; no other claim is tried in its place")]
    [MemberData(nameof(NoSubjects))]
    public async Task A_missing_or_blank_subject_is_failed(string? configured, string[] claims)
    {
        var options = new AspNetDelegationOptions { SubjectClaim = configured };

        Refused(await Answered(FakeSchemeScripts.Success(Jwt, Pairs(claims)), options));
    }

    [Theory(DisplayName = "[SEC][UC-031] a successful handler answer whose principal is not authenticated is Failed, "
        + "never Authenticated")]
    [InlineData("unauthenticated identity")]
    [InlineData("no identity")]
    [InlineData("unauthenticated first identity, authenticated second")]
    public async Task An_unauthenticated_principal_is_failed(string shape)
    {
        var anonymous = new ClaimsIdentity([new Claim("sub", User)]);
        var principal = shape switch
        {
            "unauthenticated identity" => new ClaimsPrincipal(anonymous),
            "no identity" => new ClaimsPrincipal(),
            _ => new ClaimsPrincipal([anonymous, FakeSchemeScripts.Identity(("sub", User))]),
        };

        Refused(await Answered(FakeSchemeScripts.Success(Jwt, principal)));
    }

    [Fact(DisplayName = "[SEC][UC-031] a succeeded result with a null principal is Failed")]
    public async Task A_null_principal_is_failed()
    {
        var services = Services(new FakeSchemeScripts())
            .AddSingleton<IAuthenticationService, FakeNullPrincipalService>();
        var answer = await new FakeNullPrincipalService().AuthenticateAsync(new DefaultHttpContext(), Jwt);
        Assert.True(answer.Succeeded);
        Assert.Null(answer.Principal);

        Refused(await Authenticate(Provider(), services));
    }

    [Fact(DisplayName = "[SEC][UC-031] no result is Anonymous and every other unsuccessful answer is Failed, for every "
        + "descriptor, with no challenge")]
    public async Task No_result_is_anonymous_and_a_failure_is_failed()
    {
        AuthSchemeDescriptor[] descriptors =
        [
            Bearer(),
            new("cookie", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Cookie, "session")),
            new("oidc", OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example.com/.well-known/oidc")),
        ];
        foreach (var descriptor in descriptors)
        {
            var scripts = new FakeSchemeScripts();
            var provider = new AspNetAuthenticationProvider(Jwt, descriptor);

            var none = await Authenticate(provider, Services(scripts));
            scripts.On(Jwt, AuthenticateResult.Fail("rejected"));
            var failed = await Authenticate(provider, Services(scripts));

            Assert.Equal(AuthResultKind.Anonymous, none.Kind);
            Refused(failed);
            Assert.Equal(2, scripts.Calls(Jwt));
            Assert.Equal(0, scripts.Challenges);
        }
    }

    [Fact(DisplayName = "[SEC][UC-031] a handler that throws is not answered by the provider: the exception reaches "
        + "the caller, which refuses the request")]
    public async Task A_throwing_handler_is_not_swallowed()
    {
        var scripts = new FakeSchemeScripts().On(Jwt, _ => throw new InvalidOperationException("sentinel"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Authenticate(Provider(), Services(scripts)));
    }

    [Fact(DisplayName = "[UC-031] the provider shows the scheme it delegates to, the descriptor it was given and the "
        + "descriptor's name as its own and the principal's scheme")]
    public async Task The_provider_is_named_by_its_descriptor()
    {
        var descriptor = new AuthSchemeDescriptor("company", OpenApiSecuritySchemeObject.Http("bearer"))
        {
            ResourceMetadata = new ResourceMetadata { ScopesSupported = ["read"] },
        };
        var provider = new AspNetAuthenticationProvider("ASP scheme name", descriptor);
        var scripts = new FakeSchemeScripts().Signs("ASP scheme name", ("sub", User));
        var services = scripts.AddTo(new ServiceCollection().AddLogging(), "ASP scheme name");

        var principal = PrincipalOf(await Authenticate(provider, services));

        Assert.Equal("ASP scheme name", provider.SchemeName);
        Assert.Equal("company", provider.Name);
        Assert.Same(descriptor, provider.Descriptor);
        Assert.Equal("company", principal.Scheme);
        Assert.Null(principal.CredentialId);
    }

    public static TheoryData<OpenApiSecuritySchemeObject, CredentialKind> Kinds => new()
    {
        { OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Cookie, "session"), CredentialKind.Session },
        { OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"), CredentialKind.ApiKey },
        { OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Query, "key"), CredentialKind.ApiKey },
        { OpenApiSecuritySchemeObject.Http("basic"), CredentialKind.Basic },
        { OpenApiSecuritySchemeObject.Http("BASIC"), CredentialKind.Basic },
        { OpenApiSecuritySchemeObject.Http("bearer"), CredentialKind.Bearer },
        { OpenApiSecuritySchemeObject.Http("negotiate"), CredentialKind.Bearer },
        { OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example.com/oidc"), CredentialKind.Bearer },
        {
            OpenApiSecuritySchemeObject.OAuth2(
                [new OAuthFlow(OAuthFlowKind.ClientCredentials, null, "https://id.example.com/token",
                    new Dictionary<string, string>())]),
            CredentialKind.Bearer
        },
    };

    [Theory(DisplayName = "[UC-031] the credential kind follows the descriptor and is never Pat")]
    [MemberData(nameof(Kinds))]
    public async Task The_credential_kind_follows_the_descriptor(
        OpenApiSecuritySchemeObject scheme, CredentialKind kind)
    {
        var provider = new AspNetAuthenticationProvider(Jwt, new AuthSchemeDescriptor("given", scheme));
        var scripts = new FakeSchemeScripts().Signs(Jwt, ("sub", User));

        var principal = PrincipalOf(await Authenticate(provider, Services(scripts)));

        Assert.Equal(kind, principal.CredentialKind);
    }

    [Fact(DisplayName = "[UC-031] a null or blank scheme name, a null descriptor, a blank subject claim and a null or "
        + "blank allowlist entry are refused")]
    public void Blank_configuration_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new AspNetAuthenticationProvider(null!, Bearer()));
        Assert.Throws<ArgumentException>(() => new AspNetAuthenticationProvider(" ", Bearer()));
        Assert.Throws<ArgumentNullException>(() => new AspNetAuthenticationProvider(Jwt, null!));
        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { SubjectClaim = " " });
        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { SubjectClaim = "" });
        Assert.Throws<ArgumentNullException>(() => new AspNetDelegationOptions { Claims = null! });
        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { Claims = [null!] });
        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { Claims = ["role", " "] });
        Assert.Null(new AspNetDelegationOptions().SubjectClaim);
        Assert.Empty(new AspNetDelegationOptions().Claims);
        Assert.Null(new AspNetDelegationOptions { SubjectClaim = null }.SubjectClaim);
    }

    [Fact(DisplayName = "[UC-031] a null context is refused")]
    public Task A_null_context_is_refused() =>
        Assert.ThrowsAsync<ArgumentNullException>(() => Provider().AuthenticateAsync(null!, CancellationToken.None));

    private static (string, string)[] Pairs(string[] flat) =>
        [.. flat.Chunk(2).Select(pair => (pair[0], pair[1]))];
}
