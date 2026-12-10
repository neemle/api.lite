using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c): the per-request holder, the provider that wraps it, the surface API and the MCP reader of the facade.
[Trait("Layer", "Unit")]
public sealed class LegacyHolderTests
{
    private static DefaultHttpContext Attached(IAuthenticator? host, out LegacyAuthenticatorHolder holder)
    {
        var services = new ServiceCollection().AddApiLite();
        if (host is not null) services.AddSingleton(host);
        var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        holder = LegacyAuthenticatorHolder.Attach(context, provider);
        return context;
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] the holder asks the host authenticator once and remembers the answer, a null answer included")]
    public void The_holder_memoizes()
    {
        var counting = new CountingAuthenticator("u");
        var context = Attached(counting, out var holder);
        var nobody = new CountingAuthenticator(null);
        var other = Attached(nobody, out var absent);

        Assert.Equal("u", holder.Authenticate(context));
        Assert.Equal("u", holder.Authenticate(context));
        Assert.Null(absent.Authenticate(other));
        Assert.Null(absent.Authenticate(other));

        Assert.Equal(1, counting.Count);
        Assert.Equal(1, nobody.Count);
        Assert.Same(holder, LegacyAuthenticatorHolder.Of(context));
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] the holder never answers through the facade: with no host authenticator behind it, it says no one and does not recurse")]
    public void The_holder_never_calls_the_facade()
    {
        var context = Attached(null, out var holder);

        Assert.Null(holder.Authenticate(context));
        Assert.Null(holder.Caller(context));
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] a holder over services with no IAuthenticator at all says no one")]
    public void The_holder_with_no_authenticator_says_no_one()
    {
        var provider = new ServiceCollection().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        var holder = LegacyAuthenticatorHolder.Attach(context, provider);

        Assert.Null(holder.Authenticate(context));
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] a throwing host authenticator is not memoized by the holder")]
    public void The_holder_does_not_remember_a_throw()
    {
        var throwing = new ThrowingAuthenticator();
        var context = Attached(throwing, out var holder);

        Assert.Throws<InvalidOperationException>(() => holder.Authenticate(context));
        Assert.Throws<InvalidOperationException>(() => holder.Authenticate(context));

        Assert.Equal(2, throwing.Count);
    }

    [Theory(DisplayName = "[UC-034] [APIL-156 AC4] a legacy principal exists for a user id that has a subject, with Scheme bearer, and for no other")]
    [InlineData("user", true)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData(null, false)]
    public void The_legacy_principal(string? user, bool exists)
    {
        var principal = LegacyAuthenticatorHolder.PrincipalOf(user);

        Assert.Equal(exists, principal is not null);
        if (exists)
        {
            Assert.Equal(user, principal!.Subject);
            Assert.Equal("bearer", principal.Scheme);
            Assert.Equal(CredentialKind.Bearer, principal.CredentialKind);
        }
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC4] the holder's caller keeps a blank user id and has no principal for it, and none at all for a refusal")]
    public void The_holder_caller()
    {
        var blank = Attached(new CountingAuthenticator(""), out var blankHolder);
        var user = Attached(new CountingAuthenticator("u"), out var userHolder);
        var nobody = Attached(new CountingAuthenticator(null), out var nobodyHolder);

        Assert.Equal(new McpCaller(""), blankHolder.Caller(blank));
        Assert.Equal("u", userHolder.Caller(user)!.Principal!.Subject);
        Assert.Null(nobodyHolder.Caller(nobody));
    }

    [Fact(DisplayName = "[UC-034] [APIL-156] the legacy provider is named bearer and describes http bearer")]
    public void The_provider_describes_itself()
    {
        var provider = new LegacyBearerProvider();

        Assert.Equal("bearer", provider.Name);
        Assert.Equal(AuthSchemeKind.Http, provider.Descriptor.Kind);
        Assert.Equal("bearer", provider.Descriptor.Name);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2b] the legacy provider authenticates a user id, and fails closed for none, a blank, no holder and a throw")]
    [InlineData("user", AuthResultKind.Authenticated)]
    [InlineData(null, AuthResultKind.Failed)]
    [InlineData(" ", AuthResultKind.Failed)]
    public async Task The_provider_answers(string? user, AuthResultKind kind)
    {
        var context = Attached(new CountingAuthenticator(user), out _);

        var result = await new LegacyBearerProvider().AuthenticateAsync(context, CancellationToken.None);

        Assert.Equal(kind, result.Kind);
        Assert.Equal(kind == AuthResultKind.Authenticated ? user : null, result.Principal?.Subject);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156 AC2b] the legacy provider with no holder on the request is Failed, and one that throws throws to the walk, which fails it")]
    public async Task The_provider_fails_closed()
    {
        var bare = new DefaultHttpContext();
        var throwing = Attached(new ThrowingAuthenticator(), out _);

        var none = await new LegacyBearerProvider().AuthenticateAsync(bare, CancellationToken.None);

        Assert.Equal(AuthResultKind.Failed, none.Kind);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new LegacyBearerProvider().AuthenticateAsync(throwing, CancellationToken.None));
        Assert.Equal(
            ChainVerdict.Failed,
            (await ProviderWalk.RunAsync(throwing, [new LegacyBearerProvider()], TimeSpan.FromSeconds(5), TimeProvider.System)).Verdict);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156] UseRegisteredAuthenticator() configures its surface with the provider bearer, returns the surface, and takes no second place after None()")]
    public void The_surface_api()
    {
        var auth = new ApiLiteAuthOptions();

        Assert.Same(auth.Mcp, auth.Mcp.UseRegisteredAuthenticator());
        Assert.Equal(AuthSurfaceState.Configured, auth.Mcp.State);
        Assert.Equal("bearer", Assert.Single(auth.Mcp.Entries).Provider.Name);
        Assert.Equal(AuthSurfaceState.NeverConfigured, auth.Rest.State);
        Assert.Empty(auth.Rest.Entries);
        Assert.False(auth.LegacyApplies);
        Assert.Throws<InvalidOperationException>(() => auth.Mcp.None());

        auth.Rest.None();
        Assert.Throws<InvalidOperationException>(() => auth.Rest.UseRegisteredAuthenticator());
        Assert.Throws<InvalidOperationException>(() => auth.Rest.Use(new TokenProvider("t", "x", "x")));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-156] the MCP reader answers the facade's caller, an anonymous caller for no authenticator, and refuses anything else")]
    public void The_mcp_reader()
    {
        var facade = new ProviderChainAuthenticator();
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton<IAuthenticator>(facade).BuildServiceProvider() };
        ChainStash.Write(context, ChainOutcome.Authenticated(ChainHost.Principal("p")));
        var none = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var foreign = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<IAuthenticator>(new CountingAuthenticator("u")).BuildServiceProvider(),
        };

        var caller = McpEndpoint.Authenticate(context)!;
        Assert.Equal("p", caller.UserId);
        Assert.Equal("p", caller.Principal!.Subject);
        Assert.Equal(new McpCaller(null), McpEndpoint.Authenticate(none));
        Assert.Null(McpEndpoint.Authenticate(foreign));
    }
}
