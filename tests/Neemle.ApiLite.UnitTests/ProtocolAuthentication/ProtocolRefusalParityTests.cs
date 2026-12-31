using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 AC1: on each protocol surface, the answer for a credential and an [Authorize(Scheme)] list is REST's, asked
// before the operation is known (CheckAsync) and once it is (RequireAsync). REST is the oracle: the same providers, the
// same request, the real MapApiLite.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolRefusalParityTests
{
    private const string Written = "AppScheme realm=\"login\"";

    private static readonly AuthSurface[] Surfaces = [AuthSurface.Grpc, AuthSurface.Soap, AuthSurface.WebSocket];

    private static readonly string[] Cases =
    [
        "no credential", "credential of a", "credential of b", "rejected", "challenged", "throws",
        "principal of another scheme", "header of the application",
    ];

    public static TheoryData<AuthSurface, string> Rows
    {
        get
        {
            var rows = new TheoryData<AuthSurface, string>();
            foreach (var surface in Surfaces)
            {
                foreach (var how in Cases) rows.Add(surface, how);
            }

            return rows;
        }
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] a protocol surface refuses whom REST refuses, with REST's status, "
        + "text and challenge header")]
    [MemberData(nameof(Rows))]
    public async Task A_refusal_is_rests(AuthSurface surface, string how)
    {
        var providers = Providers(how);
        var host = ProtocolAuthHost.Start(o => Array.ForEach(providers, p => o.Auth.Use(p)));
        var refused = 0;
        foreach (var list in ProtocolAuthHost.Lists)
        {
            var rest = host.Context(Prepare(how));
            await host.RestAsync(list, rest);

            var known = host.Context(Prepare(how));
            AssertSame(rest, known, await host.On(surface).RequireAsync(known, list));
            var unknown = host.Context(Prepare(how));
            AssertSame(rest, unknown, await host.On(surface).CheckAsync(unknown, [list]));
            refused += rest.Response.StatusCode == StatusCodes.Status401Unauthorized ? 1 : 0;
        }

        Assert.NotEqual(0, refused);
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] the surface's provider timeout ends the wait as on REST")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public async Task The_provider_timeout_applies(AuthSurface surface)
    {
        var bound = TimeSpan.FromHours(1);
        var time = new ManualTimeProvider();
        var deaf = ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>(), "a");
        var host = ProtocolAuthHost.Start(
            o =>
            {
                o.Auth.ProviderTimeout = bound;
                o.Auth.Use(new MetadataProviders.Described(Descriptor("a"), deaf));
            },
            time: time);
        var rest = host.Context();
        var overRest = host.RestAsync(null, rest);
        await Expire(time, bound);
        await overRest;

        var context = host.Context();
        var asked = host.On(surface).RequireAsync(context, null);
        await Expire(time, bound);

        AssertSame(rest, context, await asked);
        Assert.Equal(StatusCodes.Status401Unauthorized, rest.Response.StatusCode);
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] a host with no Auth configuration: its own authenticator answers a "
        + "protocol as it answers REST, asked once")]
    [InlineData(AuthSurface.Grpc, "user-7")]
    [InlineData(AuthSurface.Soap, "")]
    [InlineData(AuthSurface.WebSocket, "user-7")]
    [InlineData(AuthSurface.Grpc, null)]
    [InlineData(AuthSurface.Soap, null)]
    [InlineData(AuthSurface.WebSocket, null)]
    public async Task The_legacy_rule_applies(AuthSurface surface, string? user)
    {
        var authenticator = new CountingAuthenticator(user);
        var host = ProtocolAuthHost.Start(_ => { }, authenticator);
        var rest = host.Context();
        await host.RestAsync(null, rest);
        var context = host.Context();
        var check = host.On(surface);

        var before = await check.CheckAsync(context, [null]);
        AssertSame(rest, context, before);
        // A protocol stops at a refusal; asked all the same, the answer is the same and no one is asked again.
        var after = await check.RequireAsync(context, null);

        AssertSame(rest, context, after);
        Assert.Equal(2, authenticator.Count);
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] a throw of the legacy authenticator is not turned into an answer, as "
        + "on REST")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public async Task The_legacy_throw_propagates(AuthSurface surface)
    {
        var host = ProtocolAuthHost.Start(_ => { }, new ThrowingAuthenticator());
        var context = host.Context();

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.RestAsync(null, host.Context()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.On(surface).CheckAsync(context, [null]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.On(surface).RequireAsync(context, null));
        Assert.Null(ChainStash.Read(context));
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] with no Auth configuration a list that does not name \"bearer\" is "
        + "refused and the host's authenticator is not asked")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public async Task The_legacy_rule_does_not_serve_another_scheme(AuthSurface surface)
    {
        var authenticator = new CountingAuthenticator("user-7");
        var host = ProtocolAuthHost.Start(_ => { }, authenticator);
        var check = host.On(surface);
        var context = host.Context();

        Assert.NotNull(await check.CheckAsync(host.Context(), ["a"]));
        Assert.NotNull(await check.RequireAsync(context, "a"));

        Assert.Null(context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context));
        Assert.Equal(0, authenticator.Count);
        Assert.Null(await check.RequireAsync(host.Context(), "bearer"));
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] each surface walks its own providers")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public async Task A_surface_walks_its_own_providers(AuthSurface surface)
    {
        var rest = new HeaderProvider("a");
        var own = new HeaderProvider("a");
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Rest.Use(rest);
            _ = surface switch
            {
                AuthSurface.Grpc => o.Auth.Grpc.Use(own),
                AuthSurface.Soap => o.Auth.Soap.Use(own),
                _ => o.Auth.WebSocket.Use(own),
            };
        });
        var context = host.Context(c => c.Request.Headers[HeaderProvider.Header] = "a");

        Assert.Null(await host.On(surface).RequireAsync(context, null));
        Assert.Equal((0, 1), (rest.Calls, own.Calls));
    }

    private static async Task Expire(ManualTimeProvider time, TimeSpan bound)
    {
        await Settle.Until(() => time.Armed > 0);
        time.Advance(bound);
    }

    private static void AssertSame(HttpContext rest, HttpContext protocol, CallResult? refusal)
    {
        var refused = rest.Response.StatusCode == StatusCodes.Status401Unauthorized;
        Assert.Equal(refused, refusal is not null);
        Assert.Equal(
            rest.Response.Headers.WWWAuthenticate.ToString(), protocol.Response.Headers.WWWAuthenticate.ToString());
        if (refusal is null) return;
        Assert.Equal(CallStatus.Unauthenticated, refusal.Status);
        Assert.Equal("{\"error\":\"" + refusal.Text + "\"}", ProtocolAuthHost.Body(rest));
    }

    private static Action<HttpContext> Prepare(string how) => context =>
    {
        if (how.StartsWith("credential of ", StringComparison.Ordinal))
        {
            context.Request.Headers[HeaderProvider.Header] = how[^1..];
        }

        if (how == "principal of another scheme") context.Request.Headers[HeaderProvider.Header] = "a";
        if (how == "header of the application") context.Response.Headers.WWWAuthenticate = Written;
    };

    private static IAuthenticationProvider[] Providers(string how)
    {
        IAuthenticationProvider first = how switch
        {
            "rejected" => ChallengeHost.Advertised("a", FakeAuthStep.Failed(), "a.read"),
            "challenged" => ChallengeHost.Advertised(
                "a", FakeAuthStep.Challenge(new AuthChallenge("Bearer") { Realm = "own" }), "a.read"),
            "throws" => new MetadataProviders.Described(Descriptor("a"), ScriptedProvider.Failing("throws")),
            "principal of another scheme" => new HeaderProvider("a", "other", advertised: true),
            _ => new HeaderProvider("a", advertised: true),
        };
        return [first, new HeaderProvider("b", advertised: true)];
    }

    private static AuthSchemeDescriptor Descriptor(string name) =>
        MetadataProviders.OAuth2(MetadataProviders.Metadata(scopes: [name + ".read"]), name);
}
