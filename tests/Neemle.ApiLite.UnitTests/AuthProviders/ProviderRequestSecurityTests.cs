using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Review", "APIL-128 FULL 1")]
public sealed class ProviderRequestSecurityTests
{
    [Fact(DisplayName = "[SEC][UC-029] an MCP provider authenticates a request before the content-type check",
        Skip = "HELD APIL-146: a provider must authenticate a request before the content-type check; routing comment 17741791 on APIL-146")]
    public async Task Mcp_provider_authenticates_before_content_type_validation()
    {
        var auth = new RejectingProvider();
        IServiceProvider? services = null;
        RouteEndpoint? endpoint = null;

        Isolated(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(
                new ApiLiteMcpHostRegistration(
                    "ProviderRequestSecurityTests",
                    "ProbeHost",
                    _ => new ProbeHost(),
                    [new ApiLiteRequirement(typeof(IAuthenticator), "Probe.Secret")]));

            services = new ServiceCollection()
                .AddLogging()
                .AddRouting()
                .AddApiLite(o => o.Auth.Mcp.Use(auth))
                .BuildServiceProvider();

            var routes = new Routes(services);
            routes.MapApiLite();
            endpoint = routes.DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Single(e => e.RoutePattern.RawText == "/mcp");
        });

        var context = new DefaultHttpContext { RequestServices = services! };
        context.Request.Method = "POST";
        context.Request.ContentType = "text/plain";
        context.Response.Body = new MemoryStream();

        await endpoint!.RequestDelegate!(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.True(auth.Called);
    }

    private sealed class ProbeHost : McpHost;

    private sealed class RejectingProvider : IAuthenticationProvider
    {
        public bool Called { get; private set; }

        public string Name => "rejecting";

        public AuthSchemeDescriptor Descriptor { get; } =
            new("rejecting", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(
            HttpContext context, CancellationToken cancellationToken)
        {
            Called = true;
            return Task.FromResult(AuthResult.Anonymous());
        }
    }
}
