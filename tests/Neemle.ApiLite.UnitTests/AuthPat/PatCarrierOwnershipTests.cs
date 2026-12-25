using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class PatCarrierOwnershipTests
{
    private const string Jwt = "jwt.header.payload";
    private const string Pat = "pat_valid-1";

    private static FakeAuthenticationProvider JwtStub() =>
        new("jwt", FakeAuthStep.Authenticated(ChainHost.Principal("jwt-user")));

    private static ChainHost Start(PatAuthenticationProvider pat, FakeAuthenticationProvider jwt) =>
        ChainHost.Start(options =>
        {
            options.Auth.Rest.Use(pat);
            options.Auth.Rest.Use(jwt);
        }, mcp: false);

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC8] a prefixed PAT before a JWT stub passes the JWT through to it "
        + "without a lookup")]
    public async Task A_prefixed_pat_lets_a_jwt_through()
    {
        var lookups = PatLookups.Only(Pat);
        var jwt = JwtStub();
        var host = Start(Provider(lookups, new PatOptions { Prefix = "pat_" }), jwt);

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Jwt));

        Assert.Equal(200, reply.Status);
        Assert.Equal("ran:jwt-user", reply.Body);
        Assert.Equal(0, lookups.Calls);
        Assert.Equal(1, jwt.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC8] a prefixed PAT before a JWT stub still authenticates its own "
        + "token and the stub is not asked")]
    public async Task A_prefixed_pat_keeps_its_own_token()
    {
        var jwt = JwtStub();
        var host = Start(Provider(PatLookups.Only(Pat), new PatOptions { Prefix = "pat_" }), jwt);

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Pat));

        Assert.Equal(200, reply.Status);
        Assert.Equal("ran:" + Subject, reply.Body);
        Assert.Equal(0, jwt.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC8] an unprefixed PAT before a JWT stub refuses the JWT: a present "
        + "unknown token is terminal, so the stub is never asked")]
    public async Task An_unprefixed_pat_refuses_a_jwt()
    {
        var lookups = PatLookups.Only(Pat);
        var jwt = JwtStub();
        var host = Start(Provider(lookups), jwt);

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Jwt));

        Assert.Equal(401, reply.Status);
        Assert.Equal([Jwt], lookups.Tokens);
        Assert.Equal(0, jwt.Calls);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC8] a PAT listed after the stub is reached when the stub passes: the "
        + "stub answers Anonymous to a credential that is not its own")]
    public async Task A_pat_after_an_anonymous_provider_is_reached()
    {
        var stub = new FakeAuthenticationProvider("stub");
        var host = ChainHost.Start(options =>
        {
            options.Auth.Rest.Use(stub);
            options.Auth.Rest.Use(Provider(PatLookups.Only(Pat)));
        }, mcp: false);

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: Authorize(Pat));

        Assert.Equal(200, reply.Status);
        Assert.Equal(1, stub.Calls);
    }
}
