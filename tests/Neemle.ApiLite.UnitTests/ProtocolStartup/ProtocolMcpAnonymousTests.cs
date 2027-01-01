using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolStartupFixture;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC7 (threat T13 of APIL-223): configuring only a new surface ends the legacy rule for MCP too, so an MCP
// endpoint whose tools are all public answers an anonymous POST that got 401 before. This pins what it answers.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolMcpAnonymousTests
{
    private const string Call = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"t.who"}}""";

    // The host's own authenticator, which knows no caller of these requests.
    private sealed class Nobody : IAuthenticator
    {
        internal int Asked;

        public string? Authenticate(HttpContext ctx)
        {
            Asked++;
            return null;
        }
    }

    private sealed class PublicHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("t.who", "who", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, caller.UserId ?? "anonymous"));
    }

    private static async Task<(int Status, string Body)> Post(Nobody authenticator, AuthSurface? configured)
    {
        var services = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            if (configured is { } surface) options.Auth.On(surface).Use(new StubProvider("p"));
        });
        services.AddSingleton<IAuthenticator>(authenticator);
        var routes = new Routes(services.BuildServiceProvider());
        ProtocolsAlone(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(new("asm", "H", _ => new PublicHost()));
            ApiLiteRegistry.Register(ProviderHarness.Module("RestAsm"));
            if (configured is { } surface) ApiLiteRegistry.RegisterProtocol(Module(surface, "ProtocolAsm"));
            routes.MapApiLite();
        });
        return await Send(routes);
    }

    private static async Task<(int Status, string Body)> Send(Routes routes)
    {
        var endpoint = routes.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/mcp");
        var context = new DefaultHttpContext { RequestServices = routes.ServiceProvider };
        context.Request.Method = "POST";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(Call));
        var body = new MemoryStream();
        context.Response.Body = body;
        await endpoint.RequestDelegate!(context);
        return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    [Fact(DisplayName = "[SEC][APIL-241 AC7] with no surface configured the host's authenticator refuses the "
        + "anonymous POST with 401")]
    public async Task Without_a_new_surface_the_post_is_refused()
    {
        var authenticator = new Nobody();

        var answer = await Post(authenticator, null);

        Assert.Equal(401, answer.Status);
        Assert.Equal(1, authenticator.Asked);
    }

    [Theory(DisplayName = "[SEC][APIL-241 AC7] with only a new surface configured a public tool answers the anonymous "
        + "POST, and the host's authenticator is not asked")]
    [InlineData(AuthSurface.Grpc)]
    [InlineData(AuthSurface.Soap)]
    [InlineData(AuthSurface.WebSocket)]
    public async Task With_only_a_new_surface_the_post_is_anonymous(AuthSurface surface)
    {
        var authenticator = new Nobody();

        var answer = await Post(authenticator, surface);

        Assert.Equal(200, answer.Status);
        Assert.Equal(McpWire.ToolText("2", "anonymous"), answer.Body);
        Assert.Equal(0, authenticator.Asked);
    }
}
