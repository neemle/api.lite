using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class CurrentPatLiveTests
{
    private const string Token = "pat-bound-token-1";
    private const string Subject = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace PatBound;

        public sealed record HostPat(string Owner);

        public sealed class HostPats : IPatMapper<HostPat>
        {
            public PatMapping<HostPat>? From(AuthPrincipal principal) => new PatMapping<HostPat>(
                principal.Subject, new HostPat(principal.CredentialId + " of " + principal.Subject));
        }

        public sealed record Row(string Id);

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id;
        }

        [ApiController("bound")]
        public sealed class BoundController
        {
            [Get("open")]
            public Task<IResult> Open() => Task.FromResult(Results.Text("ran:open", "text/plain"));

            [Authorize]
            [McpTool("bound.token", Description = "d", Mask = "Unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Bound([CurrentPat] HostPat token) =>
                Task.FromResult(Outcome<Row>.Ok(new Row(token.Owner)));
        }

        [McpToolHost]
        public partial class BoundMcp : McpHost;
        """;

    private static readonly Lazy<LiveModule> Built = new(() => LiveModule.Compile("PatBoundLive", Source));

    [Fact(DisplayName = "[SEC][UC-031] [APIL-138 AC1] [AC2] over real HTTP the PAT provider's caller fills a "
        + "[CurrentPat] parameter through the application's mapper, another provider's caller is refused without "
        + "running, and an unknown token is a 401", Timeout = 60000)]
    public async Task The_pat_caller_fills_the_parameter()
    {
        await using var host = await LoopbackMcpHost.StartAsync(Register, Built.Value.Map);
        using var client = host.Client();

        var pat = await Call(client, Token);
        var other = await Call(client, null);
        var unknown = await Call(client, "tok-unknown");

        Assert.Equal(HttpStatusCode.OK, pat.Status);
        Assert.Contains("row:cred-1 of " + Subject, pat.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, other.Status);
        Assert.Contains("\"isError\":true", other.Body, StringComparison.Ordinal);
        Assert.Contains("Unauthorized", other.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("row:", other.Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.Status);
    }

    private static void Register(IServiceCollection services)
    {
        var assembly = Built.Value.Assembly;
        var mapper = typeof(IPatMapper<>).MakeGenericType(assembly.GetType("PatBound.HostPat")!);
        services.AddSingleton(mapper, Activator.CreateInstance(assembly.GetType("PatBound.HostPats")!)!);
        services.AddApiLite(options =>
        {
            options.Auth.Mcp.Use(new PatAuthenticationProvider((token, _) =>
                ValueTask.FromResult<PatIdentity?>(token == Token ? new PatIdentity(Subject, "cred-1") : null)));
            options.Auth.Mcp.Use(new FakeAuthenticationProvider(
                "jwt", FakeAuthStep.Authenticated(new AuthPrincipal(Subject, "jwt", CredentialKind.Bearer))));
        });
    }

    private static async Task<(HttpStatusCode Status, string Body)> Call(HttpClient client, string? token)
    {
        using var request = McpCallBody.Post("bound.token");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
