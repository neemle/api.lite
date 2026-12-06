using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, auth bypass on POST /mcp as MapApiLite() maps it: when an IAuthenticator is registered, a caller it
// rejects is answered 401 for every method, malformed bodies and notifications included, before the body is parsed
// and before the MCP host is even created. The registry is process-wide, so the one host registered here carries its
// own assembly name; no other test of this assembly maps the API.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class SecMcpEndpointAuthenticationTests
{
    private const string Initialize = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\"}";

    private static int created;

    public static TheoryData<string> Bodies => new()
    {
        Initialize,
        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}",
        "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}",
        "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"x\"}}",
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
        "not json",
        "[1]",
    };

    [Theory(DisplayName = "[SEC][UC-008] a caller the authenticator rejects gets 401 {\"error\":\"Unauthorized\"} for "
                          + "every method, a notification and a body that is not JSON, and the MCP host is never "
                          + "created")]
    [MemberData(nameof(Bodies))]
    public async Task A_rejected_caller_is_refused_before_the_body_is_read(string body)
    {
        Interlocked.Exchange(ref created, 0);

        var (status, text) = await Post(user: null, body);

        Assert.Equal(401, status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", text);
        Assert.Equal(0, Volatile.Read(ref created));
    }

    [Fact(DisplayName = "[SEC][UC-008] an accepted caller is served: initialize answers the protocol version, so the "
                        + "401 above is the authenticator's verdict and not an endpoint that refuses everything")]
    public async Task An_accepted_caller_is_served()
    {
        Interlocked.Exchange(ref created, 0);

        var (status, text) = await Post(user: "44444444-4444-4444-4444-444444444444", Initialize);

        Assert.Equal(200, status);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("2025-06-18", doc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal(1, Volatile.Read(ref created));
    }

    private static async Task<(int Status, string Text)> Post(string? user, string body)
    {
        ApiLiteRegistry.RegisterMcpHost(new ApiLiteMcpHostRegistration(
            "SecProbe.McpEndpoint", "ProbeHost", _ =>
            {
                Interlocked.Increment(ref created);
                return new ProbeHost();
            }));
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite();
        services.AddSingleton<IAuthenticator>(new FixedAuthenticator(user));
        services.AddSingleton<ITenantAccess>(new SecAccess());
        services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(false));
        services.AddSingleton<IPermissionDenialAudit>(new SecRecordingAudit());
        var provider = services.BuildServiceProvider();
        var builder = new CollectingBuilder(provider);
        builder.MapApiLite();
        var endpoint = builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/mcp");

        var ctx = new DefaultHttpContext { RequestServices = provider };
        ctx.Request.Method = "POST";
        ctx.Request.ContentType = "application/json";
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        var response = new MemoryStream();
        ctx.Response.Body = response;
        await endpoint.RequestDelegate!(ctx);
        return (ctx.Response.StatusCode, Encoding.UTF8.GetString(response.ToArray()));
    }

    private sealed class ProbeHost : McpHost;

    private sealed class FixedAuthenticator(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private sealed class CollectingBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}
