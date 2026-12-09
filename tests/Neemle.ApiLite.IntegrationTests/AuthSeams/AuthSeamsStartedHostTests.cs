using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class AuthSeamsStartedHostTests
{
    private const string Sentinel = "sentinel-credential-0c6be4d8";

    private static Task<LoopbackMcpHost> Start(AuthFixtureHostBuilder builder, FakeAuthenticationProvider fake) =>
        LoopbackMcpHost.StartAsync(
            services => builder.Services(services),
            app => app.MapGet("/who", async (HttpContext context) =>
            {
                var result = await fake.AuthenticateAsync(context, context.RequestAborted);
                return Results.Text(result.Kind.ToString());
            }));

    [Fact(DisplayName = "[UC-029] a started host reports the default ProviderTimeout, the injected clock, and the marker only on the Mcp entry it was given on")]
    public async Task A_started_host_carries_the_seams()
    {
        var time = new ManualTimeProvider();
        var fake = new FakeAuthenticationProvider("same");
        var builder = new AuthFixtureHostBuilder().WithTime(time).Rest(new FakeAuthenticationProvider("same"))
            .Configure(o => o.Auth.Mcp.Use(fake, m => m.AsResourceServer()));

        await using var host = await Start(builder, fake);
        var options = host.Services.GetRequiredService<ApiLiteOptions>();

        Assert.Equal(TimeSpan.FromSeconds(5), options.Auth.ProviderTimeout);
        Assert.Same(time, host.Services.GetRequiredService<TimeProvider>());
        Assert.True(options.Auth.Mcp.Entries.Single().IsResourceServer);
        Assert.False(options.Auth.Rest.Entries.Single().IsResourceServer);
        Assert.Empty(AuthStartup.Refusals(options.Auth, [], []));
    }

    [Fact(DisplayName = "[SEC][UC-033] over real HTTP the fake sees the request it was given and its recorded state holds no part of the sentinel credential")]
    public async Task A_credential_over_http_is_not_recorded()
    {
        var fake = new FakeAuthenticationProvider("who", FakeAuthStep.Failed());
        await using var host = await Start(new AuthFixtureHostBuilder().Mcp(fake), fake);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/who?access_token=" + Sentinel);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Sentinel);

        using var response = await client.SendAsync(request);

        Assert.Equal("Failed", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, fake.Calls);
        Assert.Equal([new FakeAuthRequest("GET", "/who", true)], fake.Seen);
        Assert.DoesNotContain(Sentinel, fake.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Sentinel, string.Join('|', fake.Seen.Select(r => r.ToString())), StringComparison.Ordinal);
    }
}
