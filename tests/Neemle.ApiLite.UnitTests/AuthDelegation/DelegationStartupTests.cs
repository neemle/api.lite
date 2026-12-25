using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DelegationStartupTests
{
    private const string RestLine = "- Auth.Rest has a provider named 'jwtBearer' for the ASP.NET authentication "
        + "scheme 'jwt', which is not registered; register its handler through AddAuthentication().";

    private const string McpLine = "- Auth.Mcp has a provider named 'jwtBearer' for the ASP.NET authentication "
        + "scheme 'jwt', which is not registered; register its handler through AddAuthentication().";

    [Theory(DisplayName = "[SEC][UC-031] a delegated scheme with no handler refuses the start-up in MapApiLite, one "
        + "line for each surface naming the surface, the provider and the scheme")]
    [InlineData("both", true, true)]
    [InlineData("rest", true, false)]
    [InlineData("mcp", false, true)]
    public void A_scheme_without_a_handler_is_refused(string surfaces, bool rest, bool mcp)
    {
        var refused = Map(
            services => new FakeSchemeScripts().AddTo(services, Oidc),
            options =>
            {
                if (surfaces == "both") options.Auth.Use(Provider());
                if (surfaces == "rest") options.Auth.Rest.Use(Provider());
                if (surfaces == "mcp") options.Auth.Mcp.Use(Provider());
            });

        var message = Assert.IsType<InvalidOperationException>(refused).Message;
        Assert.StartsWith("Neemle.ApiLite: the authentication providers cannot start:", message);
        Assert.Equal(rest, message.Contains(RestLine, StringComparison.Ordinal));
        Assert.Equal(mcp, message.Contains(McpLine, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-031] a host that never called AddAuthentication is refused")]
    public void No_authentication_at_all_is_refused()
    {
        var refused = Map(_ => { }, options => options.Auth.Rest.Use(Provider()));

        Assert.Contains(RestLine, Assert.IsType<InvalidOperationException>(refused).Message);
    }

    [Theory(DisplayName = "[UC-031] a handler registered before AddApiLite, or after it and before Build, lets the "
        + "host start")]
    [InlineData(true)]
    [InlineData(false)]
    public void Registration_order_does_not_matter(bool first)
    {
        Action<IServiceCollection> register = services => new FakeSchemeScripts().AddTo(services, Jwt);

        var refused = Map(
            first ? register : _ => { }, options => options.Auth.Use(Provider()), first ? null : register);

        Assert.Null(refused);
    }

    [Theory(DisplayName = "[SEC][UC-031] the schemes are read when MapApiLite runs: one added after Build and before "
        + "it is seen, one not there yet is refused")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_schemes_are_read_at_map_time(bool added)
    {
        var refused = Map(
            services => new FakeSchemeScripts().AddTo(services, Oidc),
            options => options.Auth.Rest.Use(Provider()),
            built: services =>
            {
                if (added)
                {
                    services.GetRequiredService<IAuthenticationSchemeProvider>()
                        .AddScheme(new AuthenticationScheme(Jwt, null, typeof(FakeSchemeHandler)));
                }
            });

        Assert.Equal(added, refused is null);
    }

    [Fact(DisplayName = "[UC-031] the refusal joins the other provider refusals in the one exception")]
    public void All_refusals_are_told_at_once()
    {
        var refused = Map(
            _ => { },
            options =>
            {
                options.Auth.ProviderTimeout = TimeSpan.Zero;
                options.Auth.Rest.Use(Provider()).Use(new FakeAuthenticationProvider("plain"));
            });

        var message = Assert.IsType<InvalidOperationException>(refused).Message;
        Assert.Contains("Auth.ProviderTimeout must be greater than zero", message);
        Assert.Contains(RestLine, message);
        Assert.DoesNotContain("'plain'", message);
    }

    [Fact(DisplayName = "[SEC][UC-031] a provider the host wraps in its own class is not inspected at start-up and "
        + "fails closed for each request")]
    public async Task A_wrapped_provider_fails_closed_per_request()
    {
        var scripts = new FakeSchemeScripts();
        var host = ChainHost.Start(
            options => options.Auth.Rest.Use(new Wrapped(Provider())), mcp: false,
            configureServices: services => scripts.AddTo(services, Oidc));
        await using var scope = host.Services.CreateAsyncScope();

        var reply = await host.Send(
            ChainHost.ProtectedPath, prepare: context => context.RequestServices = scope.ServiceProvider);

        Assert.Equal(401, reply.Status);
        Assert.Equal(0, host.Ran);
    }

    private static Exception? Map(
        Action<IServiceCollection> before, Action<ApiLiteOptions> options, Action<IServiceCollection>? after = null,
        Action<IServiceProvider>? built = null)
    {
        var services = new ServiceCollection().AddLogging().AddRouting();
        before(services);
        services.AddApiLite(options);
        after?.Invoke(services);
        var provider = services.BuildServiceProvider();
        built?.Invoke(provider);
        Exception? caught = null;
        ProviderHarness.Isolated(() =>
        {
            ApiLiteRegistry.Register(
                ProviderHarness.Module("DelegationStartAsm", ProviderHarness.Protected("C.Protected")));
            caught = Record.Exception(() => new ProviderHarness.Routes(provider).MapApiLite());
        });
        return caught;
    }

    private sealed class Wrapped(IAuthenticationProvider inner) : IAuthenticationProvider
    {
        public string Name => inner.Name;

        public AuthSchemeDescriptor Descriptor => inner.Descriptor;

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            inner.AuthenticateAsync(context, cancellationToken);
    }
}
