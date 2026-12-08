using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Runtime, unit stage): the MCP endpoint answers 415 to a body that does not declare itself JSON, after it
// has asked the authenticator and before it reads the body. The registry is process wide, so the test runs in its
// own lock and puts back what it found (as RuntimeApiLiteExtensionsTests does).
[Trait("Layer", "Unit")]
public sealed class RuntimeMcpContentTypeTests
{
    private sealed class Authenticator(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private sealed class Host : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [];
    }

    private sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();
    }

    private static void Isolated(Action action)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            try { action(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    private static (int Status, string Body) Post(IAuthenticator? authenticator, string? contentType)
    {
        var services = new ServiceCollection().AddLogging().AddApiLite();
        if (authenticator is not null) services.AddSingleton(authenticator);
        var routes = new Routes(services.BuildServiceProvider());
        routes.MapApiLite();
        var endpoint = routes.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "/mcp");
        var context = new DefaultHttpContext { RequestServices = routes.ServiceProvider };
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(
            Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}"));
        context.Response.Body = new MemoryStream();
        endpoint.RequestDelegate!(context).GetAwaiter().GetResult();
        return (context.Response.StatusCode, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
    }

    [Theory(DisplayName = "the MCP endpoint refuses a body that is not declared JSON with 415, and answers one that "
                          + "is")]
    [InlineData(null, 415)]
    [InlineData("text/plain", 415)]
    [InlineData("application/json", 200)]
    [InlineData("application/json; charset=utf-8", 200)]
    public void A_body_that_is_not_declared_json_is_refused(string? contentType, int status)
    {
        Isolated(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(new("asm", "H", _ => new Host()));

            var (answered, body) = Post(null, contentType);

            Assert.Equal(status, answered);
            Assert.Equal(status == 415, body.Contains("request body must be JSON", StringComparison.Ordinal));
        });
    }

    [Fact(DisplayName = "the authenticator is asked before the body's type: a caller it rejects is 401, not 415")]
    public void The_caller_is_asked_before_the_body()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(new("asm", "H", _ => new Host()));

            var (status, _) = Post(new Authenticator(null), "text/plain");

            Assert.Equal(401, status);
        });
    }
}
