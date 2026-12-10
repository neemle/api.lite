using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-146 (A1b): the synchronous facade only reads what the awaited step stashed, and the host's own IAuthenticator,
// registered before or after AddApiLite, is the one in force.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainFacadeTests
{
    private sealed class HostAuthenticator(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private static DefaultHttpContext Context(IServiceProvider? services = null) =>
        new() { RequestServices = services ?? new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider() };

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC3] the facade called when no outcome was stashed answers no caller, refuses the request and never returns a subject")]
    public void No_stashed_outcome_is_refused()
    {
        var context = Context();
        var facade = Assert.IsType<ProviderChainAuthenticator>(context.RequestServices.GetRequiredService<IAuthenticator>());

        Assert.Null(facade.Authenticate(context));
        Assert.Null(facade.Authenticate(context));
        Assert.Null(facade.Caller(context));
        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
        Assert.Null(ChainStash.ChallengeOf(context));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC3] a protected REST action reached without the step answers 401 and never runs")]
    public async Task A_protected_action_without_the_step_answers_401()
    {
        var host = ChainHost.Start(o => o.Auth.Rest.Use(new FakeAuthenticationProvider("a", FakeAuthStep.Authenticated(ChainHost.Principal()))), mcp: false);
        var context = new DefaultHttpContext { RequestServices = host.Services };
        context.Response.Body = new MemoryStream();

        await host.ProtectedAction(context);

        Assert.Equal(401, context.Response.StatusCode);
        Assert.Equal(0, host.Ran);
        Assert.Null(host.RanAs);
    }

    [Theory(DisplayName = "[SEC][UC-029] the facade names the subject only for an Authenticated outcome; Anonymous is an anonymous MCP caller and no REST subject; Challenge and Failed are refused")]
    [InlineData("authenticated", "user-1", true)]
    [InlineData("anonymous", null, true)]
    [InlineData("challenge", null, false)]
    [InlineData("failed", null, false)]
    public void The_facade_reads_the_outcome(string verdict, string? subject, bool caller)
    {
        var context = Context();
        var facade = (ProviderChainAuthenticator)context.RequestServices.GetRequiredService<IAuthenticator>();
        ChainStash.Write(context, verdict switch
        {
            "authenticated" => ChainOutcome.Authenticated(ChainHost.Principal()),
            "anonymous" => ChainOutcome.Anonymous,
            "challenge" => ChainOutcome.Challenged(ChainHost.Bearer()),
            _ => ChainOutcome.Failed,
        });

        Assert.Equal(subject, facade.Authenticate(context));
        var read = facade.Caller(context);
        Assert.Equal(caller, read is not null);
        Assert.Equal(subject, read?.UserId);
        Assert.Equal(verdict == "authenticated" ? subject : null, read?.Principal?.Subject);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146] AddApiLite registers the facade, and a host's IAuthenticator registered before or after it is the one in force")]
    public void A_host_authenticator_wins_in_both_orders()
    {
        var own = new HostAuthenticator("u");

        var none = new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();
        var before = new ServiceCollection().AddLogging().AddSingleton<IAuthenticator>(own).AddApiLite().BuildServiceProvider();
        var after = new ServiceCollection().AddLogging().AddApiLite().AddSingleton<IAuthenticator>(own).BuildServiceProvider();

        Assert.IsType<ProviderChainAuthenticator>(none.GetRequiredService<IAuthenticator>());
        Assert.Same(own, before.GetRequiredService<IAuthenticator>());
        Assert.Same(own, after.GetRequiredService<IAuthenticator>());
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 C3] with the facade registered a host with neither an IAuthenticator nor a provider is still refused naming IAuthenticator, and a host authenticator in either order starts")]
    [InlineData("none", true)]
    [InlineData("before", false)]
    [InlineData("after", false)]
    [InlineData("provider", false)]
    public void The_facade_is_not_a_host_authenticator(string arrangement, bool refused)
    {
        var module = new ApiLiteModule("ChainStart", _ => { }, "\"/p\":{}", "\"S\":{}", Protected("ChainController.Secret"));
        Isolated(() =>
        {
            ApiLiteRegistry.Register(module);
            var services = new ServiceCollection().AddLogging().AddRouting();
            if (arrangement == "before") services.AddSingleton<IAuthenticator>(new HostAuthenticator("u"));
            services.AddApiLite(o =>
            {
                if (arrangement == "provider") o.Auth.Rest.Use(new StubProvider("bearer"));
            });
            if (arrangement == "after") services.AddSingleton<IAuthenticator>(new HostAuthenticator("u"));
            var routes = new Routes(services.BuildServiceProvider());

            if (refused)
            {
                var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());
                Assert.Contains("Neemle.ApiLite.IAuthenticator, needed by ChainStart: ChainController.Secret", thrown.Message, StringComparison.Ordinal);
                Assert.Contains("options.Auth.Rest.Use(provider)", thrown.Message, StringComparison.Ordinal);
                Assert.Empty(routes.DataSources);
            }
            else
            {
                routes.MapApiLite();
                Assert.NotEmpty(routes.DataSources);
            }
        });
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C3] a host that removed every IAuthenticator registration is a host with none, and the check answers for the other services as the provider does")]
    public void The_check_follows_the_registrations()
    {
        var services = new ServiceCollection().AddLogging().AddApiLite();
        services.AddSingleton<IAuthorizer>(new McpSecurityFixtures.Authorizer());
        services.RemoveAll<IAuthenticator>();
        var provider = services.BuildServiceProvider();
        var check = new FacadeAwareServiceCheck(provider.GetRequiredService<IServiceProviderIsService>(), provider.GetRequiredService<FacadeRegistration>());

        Assert.False(check.IsService(typeof(IAuthenticator)));
        Assert.True(check.IsService(typeof(IAuthorizer)));
        Assert.False(check.IsService(typeof(IPermissionDenialAudit)));
        Assert.Null(provider.GetService<IAuthenticator>());
        Assert.False(provider.GetRequiredService<FacadeRegistration>().IsActive);
        Assert.True(new FacadeRegistration(new ServiceCollection().AddApiLite()).IsActive);
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C3] the check answers true for IAuthenticator when a host registered its own, and false while the facade is the one in force")]
    public void The_check_tells_a_host_authenticator_from_the_facade()
    {
        var own = new ServiceCollection().AddLogging().AddApiLite().AddSingleton<IAuthenticator>(new HostAuthenticator("u")).BuildServiceProvider();
        var facade = new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();

        Assert.True(Check(own).IsService(typeof(IAuthenticator)));
        Assert.False(Check(facade).IsService(typeof(IAuthenticator)));
    }

    private static FacadeAwareServiceCheck Check(ServiceProvider provider) =>
        new(provider.GetRequiredService<IServiceProviderIsService>(), provider.GetRequiredService<FacadeRegistration>());
}
