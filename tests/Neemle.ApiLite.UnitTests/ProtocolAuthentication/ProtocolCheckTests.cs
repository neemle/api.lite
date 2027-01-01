using System.IO.Pipelines;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 AC2 and AC3: the check before the operation is known walks each distinct scheme list until one accepts the
// caller and stores nothing; what is stored is the walk over the operation's own list; a provider is asked once per
// request; a refusal before the operation is known carries the first list's challenge.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolCheckTests
{
    [Fact(DisplayName = "[SEC][APIL-272 AC2] each distinct list is walked until one accepts the caller, and nothing "
        + "is stored")]
    public async Task The_check_stores_nothing()
    {
        var (a, b) = (new HeaderProvider("a"), new HeaderProvider("b"));
        var (host, check) = Grpc(a, b);
        var context = host.Context(Present("b"));
        var services = context.RequestServices;

        Assert.Null(await check.CheckAsync(context, ["a", "a", "b", "a,b"]));

        Assert.Equal((1, 1), (a.Calls, b.Calls));
        Assert.Null(ChainStash.Read(context));
        Assert.Same(services, context.RequestServices);
        Assert.Empty(context.Response.Headers);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a list after the one that accepts the caller is not walked")]
    public async Task The_check_stops_at_the_first_list_that_accepts()
    {
        var (a, b) = (new HeaderProvider("a"), new HeaderProvider("b"));
        var (host, check) = Grpc(a, b);

        Assert.Null(await check.CheckAsync(host.Context(Present("a")), ["a", "b"]));

        Assert.Equal((1, 0), (a.Calls, b.Calls));
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC2] two operations with different lists: the stored caller is the walk over "
        + "the operation's own list")]
    [InlineData("b", "b")]
    [InlineData("a", null)]
    public async Task The_operations_list_decides(string operation, string? scheme)
    {
        var (host, check) = Grpc(new HeaderProvider("a"), new HeaderProvider("b"));
        var context = host.Context(Present("b"));

        Assert.Null(await check.CheckAsync(context, ["a", "b"]));
        var refusal = await check.RequireAsync(context, operation);

        Assert.Equal(scheme is null, refusal is not null);
        Assert.Equal(scheme, ChainStash.Read(context)!.Principal?.Scheme);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a provider of the operation's list that rejects the credential ends the "
        + "walk, whatever an earlier list accepted")]
    public async Task An_earlier_lists_caller_is_not_the_operations()
    {
        var a = new FakeAuthenticationProvider("a", FakeAuthStep.Failed());
        var (host, check) = Grpc(a, new HeaderProvider("b"));
        var context = host.Context(Present("b"));

        Assert.Null(await check.CheckAsync(context, ["b", "a,b"]));
        Assert.Equal(0, a.Calls);

        Assert.NotNull(await check.RequireAsync(context, "a,b"));
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] an operation that needs no caller stores the walk over every provider")]
    public async Task An_open_operation_stores_its_walk()
    {
        var a = new FakeAuthenticationProvider("a", FakeAuthStep.Failed());
        var (host, check) = Grpc(a, new HeaderProvider("b"));
        var context = host.Context(Present("b"));

        Assert.Null(await check.CheckAsync(context, ["b"]));
        await check.StoreAsync(context, null);

        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC3] a provider is asked at most once per request, whatever it answered")]
    [InlineData(null)]
    [InlineData("a")]
    [InlineData("b")]
    public async Task A_provider_is_asked_once(string? credential)
    {
        var (a, b) = (new HeaderProvider("a"), new HeaderProvider("b"));
        var rejecting = new FakeAuthenticationProvider("c", FakeAuthStep.Failed());
        var (host, check) = Grpc(a, b, rejecting);
        var context = host.Context(Present(credential));

        await check.CheckAsync(context, ["c", "a", "b", "a,b", null]);
        await check.RequireAsync(context, "a,b");
        await check.RequireAsync(context, null);

        // With the credential of "a", the check is over before "b" is walked, and no later walk reaches it.
        Assert.Equal((1, credential == "a" ? 0 : 1, 1), (a.Calls, b.Calls, rejecting.Calls));
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC3] the answers are of one request: the next one asks again")]
    public async Task The_next_request_asks_again()
    {
        var a = new HeaderProvider("a");
        var (host, check) = Grpc(a);

        Assert.Null(await check.CheckAsync(host.Context(Present("a")), ["a"]));
        Assert.NotNull(await check.CheckAsync(host.Context(), ["a"]));

        Assert.Equal(2, a.Calls);
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC3] a refusal before the operation is known carries the first list's "
        + "challenge")]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public async Task The_first_lists_challenge(string first, string second)
    {
        var (host, check) = Grpc(
            new HeaderProvider("a", advertised: true), new HeaderProvider("b", advertised: true));
        var context = host.Context();

        var refusal = await check.CheckAsync(context, [first, second]);

        Assert.Equal((CallStatus.Unauthenticated, "Unauthorized"), (refusal!.Status, refusal.Text));
        Assert.Equal($"Bearer scope=\"{first}.read\"", context.Response.Headers.WWWAuthenticate.ToString());
        Assert.Null(ChainStash.Read(context)!.Principal);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a host's authenticator used as a provider is walked after the check, "
        + "asked once")]
    public async Task The_registered_authenticator_is_asked_once()
    {
        var authenticator = new CountingAuthenticator("user-7");
        var host = ProtocolAuthHost.Start(
            o =>
            {
                o.Auth.Rest.UseRegisteredAuthenticator();
                o.Auth.Grpc.UseRegisteredAuthenticator();
            },
            authenticator);
        var check = host.On(AuthSurface.Grpc);
        var context = host.Context();

        Assert.Null(await check.CheckAsync(context, ["bearer"]));
        Assert.Null(await check.RequireAsync(context, "bearer"));

        Assert.Equal("user-7", ChainStash.Read(context)!.Principal!.Subject);
        Assert.Equal(1, authenticator.Count);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC3] a provider asked after the protocol read the body reads it from its "
        + "start")]
    public async Task The_body_is_rewound_for_a_later_provider()
    {
        var reader = new BodyProvider();
        var (host, check) = Grpc(new HeaderProvider("a"), reader);
        var context = host.Context(Present("a"));
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("signed"));
        Assert.Null(await check.CheckAsync(context, ["a"]));
        context.Request.Body.Position = context.Request.Body.Length;

        Assert.NotNull(await check.RequireAsync(context, "body"));

        Assert.Equal("signed", reader.Read);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC1] a header a provider writes itself is kept for the operation whose list "
        + "names it, as on REST, and the check that accepts leaves none")]
    public async Task A_providers_own_header_follows_its_list()
    {
        var writer = new HeaderWriter();
        var (host, check) = Grpc(writer, new HeaderProvider("b"));
        var context = host.Context(Present("b"));
        var rest = host.Context(Present("b"));
        await host.RestAsync("a", rest);

        Assert.Null(await check.CheckAsync(context, ["a", "b"]));
        Assert.Empty(context.Response.Headers);
        Assert.NotNull(await check.RequireAsync(context, "a"));

        Assert.Equal(HeaderWriter.Written, rest.Response.Headers.WWWAuthenticate.ToString());
        Assert.Equal(HeaderWriter.Written, context.Response.Headers.WWWAuthenticate.ToString());
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a service with no list to walk is refused and no provider is asked")]
    public async Task No_list_accepts_no_one()
    {
        var a = new HeaderProvider("a");
        var (host, check) = Grpc(a);
        var context = host.Context(Present("a"));

        Assert.NotNull(await check.CheckAsync(context, []));

        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
        Assert.Equal(0, a.Calls);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a request with no IAuthenticator at all is refused, and no provider is "
        + "asked")]
    public async Task No_authenticator_accepts_no_one()
    {
        var a = new HeaderProvider("a");
        var (host, check) = Grpc(a);
        var context = host.Context(Present("a"));
        context.RequestServices = new ServiceCollection().BuildServiceProvider();

        // The list is the open one, so that only the missing authenticator can refuse.
        Assert.NotNull(await check.CheckAsync(context, [null]));

        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
        Assert.Equal(0, a.Calls);
    }

    [Fact(DisplayName = "[SEC][APIL-272 AC2] a refusal stands for the rest of the request, and a host's own "
        + "authenticator is not asked after it")]
    public async Task A_refusal_stands()
    {
        var authenticator = new CountingAuthenticator("user-7");
        var rejecting = new FakeAuthenticationProvider("a", FakeAuthStep.Failed());
        var host = ProtocolAuthHost.Start(o => o.Auth.Use(rejecting), authenticator);
        var check = host.On(AuthSurface.Grpc);
        var context = host.Context();

        Assert.NotNull(await check.CheckAsync(context, ["a"]));
        Assert.NotNull(await check.CheckAsync(context, ["a"]));
        Assert.NotNull(await check.RequireAsync(context, "a"));

        Assert.Null(context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context));
        Assert.Equal((1, 0), (rejecting.Calls, authenticator.Count));
    }

    [Fact(DisplayName = "[APIL-272] a body that cannot be rewound is left as it is")]
    public async Task A_body_that_cannot_seek_is_left()
    {
        var (host, check) = Grpc(new HeaderProvider("a"));
        var context = host.Context(Present("a"));
        context.Request.Body = new Pipe().Reader.AsStream();

        Assert.Null(await check.RequireAsync(context, "a"));
    }

    private static Action<HttpContext> Present(string? credential) => context =>
    {
        if (credential is not null) context.Request.Headers[HeaderProvider.Header] = credential;
    };

    // The REST surface is given the same providers, so that the host starts.
    private static (ProtocolAuthHost Host, ProtocolAuthentication Check) Grpc(
        params IAuthenticationProvider[] providers)
    {
        var host = ProtocolAuthHost.Start(o => Array.ForEach(providers, p => o.Auth.Use(p)));
        return (host, host.On(AuthSurface.Grpc));
    }

    private sealed class HeaderWriter : IAuthenticationProvider
    {
        internal const string Written = "Own realm=\"a\"";

        public string Name => "a";

        public AuthSchemeDescriptor Descriptor { get; } = new("a", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            context.Response.Headers.WWWAuthenticate = Written;
            return Task.FromResult(AuthResult.Failed());
        }
    }

    private sealed class BodyProvider : IAuthenticationProvider
    {
        internal string? Read { get; private set; }

        public string Name => "body";

        public AuthSchemeDescriptor Descriptor { get; } = new("body", OpenApiSecuritySchemeObject.Http("bearer"));

        public async Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
            Read = await reader.ReadToEndAsync(cancellationToken);
            return AuthResult.Anonymous();
        }
    }
}
