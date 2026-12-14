using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using static Neemle.ApiLite.Tests.LegacyHost;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c) AC3 and the D1 reading: once the step has run, the IAuthenticator the request resolves is the facade, in
// either registration order; the original authenticator is reached through the holder, exactly once per request, and
// never through the container, which would recurse into the facade.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class LegacyRecursionTests
{
    private static async Task<(DefaultHttpContext Context, CountingAuthenticator Counting, ChainHost Host)> Stepped(
        bool first, Action<ApiLiteOptions>? options = null)
    {
        var counting = new CountingAuthenticator("u");
        var host = Start(counting, first, options, mcp: false);
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;
        var context = new DefaultHttpContext { RequestServices = host.Services };
        await step.RunAsync(context);
        return (context, counting, host);
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC3] resolving IAuthenticator from the request after the step yields the facade, which reaches the host authenticator exactly once, in either registration order")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_facade_reaches_the_original_once(bool first)
    {
        var (context, counting, host) = await Stepped(first);

        var facade = Assert.IsType<ProviderChainAuthenticator>(context.RequestServices.GetRequiredService<IAuthenticator>());
        Assert.Same(facade, context.RequestServices.GetService<IAuthenticator>());
        Assert.Equal("u", facade.Authenticate(context));
        Assert.Equal("u", facade.Authenticate(context));

        Assert.Equal(1, counting.Count);
        Assert.Same(counting, host.Services.GetRequiredService<IAuthenticator>());
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC3] the step wraps the request services once: a second run changes nothing and asks no one")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_step_wraps_once(bool first)
    {
        var (context, counting, host) = await Stepped(first);
        var wrapped = context.RequestServices;
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;

        await step.RunAsync(context);

        Assert.Same(wrapped, context.RequestServices);
        Assert.Equal(0, counting.Count);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] with a surface configured the step also swaps in the facade, walks the list and never asks the host authenticator")]
    public async Task A_configured_host_gets_the_facade_and_the_walk()
    {
        var provider = new TokenProvider("t", "tok", "provider-user");
        var (context, counting, _) = await Stepped(false, o => o.Auth.Rest.Use(provider));
        context.Request.Headers.Authorization = "Bearer tok";

        var facade = Assert.IsType<ProviderChainAuthenticator>(context.RequestServices.GetRequiredService<IAuthenticator>());

        Assert.Equal(0, counting.Count);
        Assert.Null(facade.Authenticate(context));
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] a request with no host authenticator at all is left as it is: the step adds no wrapper")]
    public async Task No_authenticator_is_not_wrapped()
    {
        var host = ChainHost.Start(_ => { }, rest: false, protectedMcp: false, configureServices: s => s.RemoveAll<IAuthenticator>());
        var step = new AuthChainStep(AuthSurface.Mcp, [], TimeSpan.FromSeconds(1));
        var context = new DefaultHttpContext { RequestServices = host.Services };

        await step.RunAsync(context);

        Assert.Same(host.Services, context.RequestServices);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC3] a request whose IAuthenticator is the facade is not wrapped")]
    public async Task The_facade_is_not_wrapped()
    {
        var host = ChainHost.Start(o => o.Auth.Rest.Use(new TokenProvider("t", "tok", "u")), mcp: false);
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;
        var context = new DefaultHttpContext { RequestServices = host.Services };

        await step.RunAsync(context);

        Assert.Same(host.Services, context.RequestServices);
    }
}
