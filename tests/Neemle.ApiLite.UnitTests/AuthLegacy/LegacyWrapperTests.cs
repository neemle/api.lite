using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.LegacyHost;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c) AC1, AC4, AC5: a host with an IAuthenticator and no Auth configuration is the provider "bearer" on both
// surfaces, answers as it always did, and reaches McpCaller.Principal.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class LegacyWrapperTests
{
    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC1] a host with an IAuthenticator and no Auth configuration is provider bearer (http) on both surfaces and both states stay NeverConfigured, in either registration order")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_registry_shows_bearer_on_both_surfaces(bool first)
    {
        var host = Start(new CountingAuthenticator("u"), first, capture: new CaptureMcpHost());
        var auth = host.Services.GetRequiredService<ApiLiteOptions>().Auth;

        foreach (var surface in new[] { auth.Rest, auth.Mcp })
        {
            var entry = Assert.Single(surface.Entries);
            Assert.Equal("bearer", entry.Provider.Name);
            Assert.Equal(AuthSchemeKind.Http, entry.Provider.Descriptor.Kind);
            Assert.False(entry.IsResourceServer);
            Assert.Equal(AuthSurfaceState.NeverConfigured, surface.State);
        }
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] a host with no IAuthenticator of its own gets no legacy provider on either surface")]
    public void No_host_authenticator_seeds_nothing()
    {
        var host = ChainHost.Start(_ => { }, rest: false, protectedMcp: false);
        var auth = host.Services.GetRequiredService<ApiLiteOptions>().Auth;

        Assert.Empty(auth.Rest.Entries);
        Assert.Empty(auth.Mcp.Entries);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] a surface configured explicitly is not given the legacy provider, and neither is the other one")]
    public void A_configured_host_seeds_nothing()
    {
        var host = Start(new CountingAuthenticator("u"), options: o => o.Auth.Rest.Use(new TokenProvider("t", "x", "x")), mcp: false);
        var auth = host.Services.GetRequiredService<ApiLiteOptions>().Auth;

        Assert.Equal("t", Assert.Single(auth.Rest.Entries).Provider.Name);
        Assert.Empty(auth.Mcp.Entries);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] seeding the legacy provider twice leaves one entry per surface")]
    public void Seeding_is_idempotent()
    {
        var auth = new ApiLiteAuthOptions();

        Assert.True(auth.LegacyApplies);
        auth.SeedLegacy();
        auth.SeedLegacy();

        Assert.Single(auth.Rest.Entries);
        Assert.Single(auth.Mcp.Entries);
        Assert.True(auth.LegacyApplies);
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC1] a 401 from a legacy host is byte-identical to the merge base's: status, content type, body, and no WWW-Authenticate, on REST and on MCP")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_legacy_401_is_the_merge_base_401(bool first)
    {
        var host = Start(new CountingAuthenticator(null), first, capture: new CaptureMcpHost());

        foreach (var reply in new[] { await GetProtected(host), await CallTool(host) })
        {
            Assert.Equal(401, reply.Status);
            Assert.Equal("application/json", reply.Context.Response.ContentType);
            Assert.Equal(UnauthorizedGolden, reply.Body);
            Assert.Null(reply.Challenge);
            Assert.False(reply.Context.Response.Headers.ContainsKey("WWW-Authenticate"));
        }
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] a legacy host's user is served on REST and on MCP, as it always was")]
    public async Task A_legacy_user_is_served()
    {
        var capture = new CaptureMcpHost();
        var host = Start(new CountingAuthenticator("legacy-user"), capture: capture);

        var rest = await GetProtected(host);
        var mcp = await CallTool(host);

        Assert.Equal(200, rest.Status);
        Assert.Equal("ran:legacy-user", rest.Body);
        Assert.Equal(200, mcp.Status);
        Assert.Equal("legacy-user", capture.Caller!.UserId);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] a public action never asks the legacy authenticator")]
    public async Task A_public_action_asks_no_one()
    {
        var counting = new CountingAuthenticator("u");
        var host = Start(counting, mcp: false);

        var reply = await host.Send(ChainHost.OpenPath);

        Assert.Equal(200, reply.Status);
        Assert.Equal(0, counting.Count);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC1] a legacy authenticator that throws propagates on REST and on MCP, is not memoized, and is asked again by the next request")]
    public async Task A_throwing_legacy_authenticator_propagates()
    {
        var throwing = new ThrowingAuthenticator();
        var host = Start(throwing, capture: new CaptureMcpHost());

        await Assert.ThrowsAsync<InvalidOperationException>(() => GetProtected(host));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GetProtected(host));
        await Assert.ThrowsAsync<InvalidOperationException>(() => CallTool(host));

        Assert.Equal(3, throwing.Count);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC4] a McpCaller built with a user id alone has no Principal and the same UserId")]
    public void The_one_argument_caller_has_no_principal()
    {
        var caller = new McpCaller("u");

        Assert.Equal("u", caller.UserId);
        Assert.Null(caller.Principal);
        Assert.Equal(new McpCaller("u", null), caller);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC4] a legacy host's caller carries a Principal with Scheme bearer and the same subject as UserId")]
    public async Task A_legacy_caller_carries_a_bearer_principal()
    {
        var capture = new CaptureMcpHost();
        var host = Start(new CountingAuthenticator("legacy-user"), capture: capture, rest: false);

        await CallTool(host);

        var principal = capture.Caller!.Principal!;
        Assert.Equal("legacy-user", principal.Subject);
        Assert.Equal("legacy-user", capture.Caller.UserId);
        Assert.Equal("bearer", principal.Scheme);
        Assert.Equal(CredentialKind.Bearer, principal.CredentialKind);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC4] a blank legacy user id keeps UserId and leaves Principal null, because a principal has a subject")]
    public async Task A_blank_legacy_user_has_no_principal()
    {
        var capture = new CaptureMcpHost();
        var host = Start(new CountingAuthenticator(""), capture: capture, rest: false);

        var reply = await CallTool(host);

        Assert.Equal(200, reply.Status);
        Assert.Equal("", capture.Caller!.UserId);
        Assert.Null(capture.Caller.Principal);
    }

    [Fact(DisplayName = "[UC-029] [APIL-156 AC4] a provider's principal reaches McpCaller.Principal with the same Subject as UserId")]
    public async Task A_provider_principal_reaches_the_caller()
    {
        var capture = new CaptureMcpHost();
        var host = ChainHost.Start(
            o => o.Auth.Mcp.Use(new TokenProvider("t", "tok", "provider-user")), rest: false,
            mcpHost: new ApiLiteMcpHostRegistration(
                "ChainAsm", "ChainHost", _ => capture, [new ApiLiteRequirement(typeof(IAuthenticator), "Cap.Tool")]));

        await CallTool(host, "tok");

        Assert.Equal("provider-user", capture.Caller!.UserId);
        Assert.Equal("provider-user", capture.Caller.Principal!.Subject);
        Assert.Equal("token", capture.Caller.Principal.Scheme);
    }

    [Fact(DisplayName = "[UC-029] [APIL-156 AC4] an anonymous caller has no UserId and no Principal")]
    public async Task An_anonymous_caller_has_neither()
    {
        var capture = new CaptureMcpHost();
        var host = ChainHost.Start(
            o => o.Auth.Mcp.Use(new TokenProvider("t", "tok", "provider-user")), rest: false,
            mcpHost: new ApiLiteMcpHostRegistration(
                "ChainAsm", "ChainHost", _ => capture, [new ApiLiteRequirement(typeof(IAuthenticator), "Cap.Tool")]));

        await CallTool(host);

        Assert.Null(capture.Caller!.UserId);
        Assert.Null(capture.Caller.Principal);
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC5] the legacy authenticator is asked once per MCP POST, however often the facade is read, and once per protected REST request")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_legacy_authenticator_is_asked_once_per_request(bool first)
    {
        var counting = new CountingAuthenticator("u");
        var capture = new CaptureMcpHost();
        var host = Start(counting, first, capture: capture);

        await CallTool(host);
        Assert.Equal(1, counting.Count);
        Assert.Equal(1, capture.Calls);

        await CallTool(host);
        Assert.Equal(2, counting.Count);

        await GetProtected(host);
        Assert.Equal(3, counting.Count);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC5] one request's facade reads, from either end, ask the legacy authenticator once")]
    public async Task Facade_reads_are_memoized()
    {
        var counting = new CountingAuthenticator("u");
        var host = Start(counting, mcp: false);
        var step = host.Endpoint(ChainHost.ProtectedPath).Metadata.GetMetadata<AuthChainStep>()!;
        var context = new DefaultHttpContext { RequestServices = host.Services };
        await step.RunAsync(context);
        var facade = (ProviderChainAuthenticator)context.RequestServices.GetRequiredService<IAuthenticator>();

        Assert.Equal("u", facade.Authenticate(context));
        Assert.Equal("u", facade.Caller(context)!.UserId);
        Assert.Equal("u", facade.Authenticate(context));

        Assert.Equal(1, counting.Count);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC6] every test of the legacy tree names its item, and each of the two use cases has a security row")]
    public void The_display_names_carry_the_prefixes()
    {
        var names = typeof(LegacyWrapperTests).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(LegacyWrapperTests).Namespace && t.Name.StartsWith("Legacy", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods())
            .SelectMany(m => m.GetCustomAttributes(typeof(FactAttribute), true).Cast<FactAttribute>())
            .Select(a => a.DisplayName!)
            .Where(n => n.Contains("[APIL-156", StringComparison.Ordinal))
            .ToList();

        Assert.True(names.Count > 20);
        Assert.Contains(names, n => n.StartsWith("[SEC][UC-029]", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("[SEC][UC-034]", StringComparison.Ordinal));
        Assert.All(names, n => Assert.Matches(@"^(\[SEC\])?\[UC-0(29|34)\] \[APIL-156", n));
    }
}
