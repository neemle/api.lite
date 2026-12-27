using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ResponseHeaderTests
{
    private const string User = "55555555-5555-5555-5555-555555555555";

    private const string Ping = """{"jsonrpc":"2.0","id":1,"method":"ping"}""";

    private static readonly (string Name, string Value)[] Configured =
        [("X-Content-Type-Options", "nosniff"), ("X-Host-Tag", "a b"), ("X-Second", "2")];

    private static void Map(IEndpointRouteBuilder routes) => RegistryAlone.Run((modules, hosts) =>
    {
        modules.Add(new ApiLiteModule("headers", api =>
        {
            api.MapGet("/api/status/{code:int}", (int code) => Results.StatusCode(code));
            api.MapGet("/api/own", (HttpContext context) =>
            {
                context.Response.Headers["X-Host-Tag"] = "mine";
                return Results.Ok();
            });
        }, "", ""));
        hosts.Add(LegacyPinHost.Registration);
        routes.MapApiLite();
        return 0;
    });

    private static Task<LoopbackMcpHost> Start(params (string Name, string Value)[] headers) =>
        Start(
            app =>
            {
                Map(app);
                app.MapGet("/host-mapped", () => "own");
            },
            headers);

    private static Task<LoopbackMcpHost> Start(
        Action<WebApplication> routes, params (string Name, string Value)[] headers) =>
        LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddApiLite(options =>
                {
                    LegacyPinHost.Configure(options);
                    options.Mcp.Eras = McpEras.Both;
                    foreach (var (name, value) in headers) options.ResponseHeaders[name] = value;
                });
                services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
            },
            routes);

    private static HttpRequestMessage Request(HttpMethod method, string path, string? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(SecHeaderAuthenticator.Header, User);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<HttpResponseMessage> Send(LoopbackMcpHost host, HttpRequestMessage request)
    {
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static List<string> Values(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? [.. values] : [];

    private static void Carries(HttpResponseMessage response)
    {
        foreach (var (name, value) in Configured) Assert.Equal([value], Values(response, name));
    }

    [Theory(DisplayName = "[SEC][APIL-209 AC4] every answer of a mapped endpoint carries each configured header once")]
    [InlineData("GET", "/api/status/200", null, 200)]
    [InlineData("GET", "/api/status/201", null, 201)]
    [InlineData("GET", "/api/status/400", null, 400)]
    [InlineData("GET", "/api/status/401", null, 401)]
    [InlineData("GET", "/api/status/403", null, 403)]
    [InlineData("GET", "/api/status/404", null, 404)]
    [InlineData("POST", "/mcp", """{"jsonrpc":"2.0","id":2,"method":"tools/other"}""", 200)]
    [InlineData("GET", "/openapi.json", null, 200)]
    [InlineData("POST", "/mcp", Ping, 200)]
    [InlineData("POST", "/mcp", """{"jsonrpc":"2.0","method":"notifications/initialized"}""", 202)]
    public async Task Every_answer_carries_the_headers(string method, string path, string? body, int status)
    {
        await using var host = await Start(Configured);

        using var response = await Send(host, Request(new HttpMethod(method), path, body));

        Assert.Equal(status, (int)response.StatusCode);
        Carries(response);
    }

    [Fact(DisplayName = "[SEC][APIL-209 AC4] a refused origin and a streamed answer carry the headers")]
    public async Task Refusals_and_streams_carry_the_headers()
    {
        await using var host = await Start(Configured);
        var foreign = Request(HttpMethod.Post, "/mcp", Ping);
        foreign.Headers.Add("Origin", "https://elsewhere.example");

        using var refused = await Send(host, foreign);
        using var streamed = await Send(host, McpListenHttpRig.Request(user: User));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Carries(refused);
        Assert.Equal("text/event-stream", streamed.Content.Headers.ContentType?.MediaType);
        Carries(streamed);
    }

    [Fact(DisplayName = "[SEC][APIL-209 AC4] the protected-resource metadata and a 401 of the MCP "
        + "endpoint carry the headers")]
    public async Task Metadata_and_a_challenge_carry_the_headers()
    {
        await using var host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(options =>
            {
                LegacyPinHost.Configure(options);
                options.PublicBaseUrl = "https://api.example";
                options.Auth.Mcp.Use(MetadataProviders.Provider(MetadataProviders.OAuth2()));
                foreach (var (name, value) in Configured) options.ResponseHeaders[name] = value;
            }),
            Map);

        using var metadata = await Send(
            host, new HttpRequestMessage(HttpMethod.Get, "/.well-known/oauth-protected-resource/mcp"));
        using var challenged = await Send(host, Request(HttpMethod.Post, "/mcp", Ping));

        Assert.Equal(HttpStatusCode.OK, metadata.StatusCode);
        Carries(metadata);
        Assert.Equal(HttpStatusCode.Unauthorized, challenged.StatusCode);
        Carries(challenged);
    }

    [Fact(DisplayName = "[APIL-209 AC5] a header the answer already carries is kept, and no other endpoint gets one")]
    public async Task An_answers_own_header_wins_and_the_scope_is_the_librarys()
    {
        await using var host = await Start(Configured);

        using var own = await Send(host, Request(HttpMethod.Get, "/api/own"));
        using var outside = await Send(host, Request(HttpMethod.Get, "/host-mapped"));

        Assert.Equal(["mine"], Values(own, "X-Host-Tag"));
        foreach (var (name, _) in Configured) Assert.Empty(Values(outside, name));
    }

    [Theory(DisplayName = "[APIL-209 AC3] with nothing configured the library adds no header")]
    [InlineData("/api/status/409")]
    [InlineData("/openapi.json")]
    public async Task Nothing_is_added_by_default(string path)
    {
        await using var host = await Start();

        using var response = await Send(host, Request(HttpMethod.Get, path));

        foreach (var (name, _) in Configured) Assert.Empty(Values(response, name));
    }

    [Theory(DisplayName = "[SEC][APIL-209 AC6] a name that is no token, a reserved name in any case, or a value that "
                          + "cannot be sent stops the mapping, naming the header and not the value")]
    [InlineData("", "v")]
    [InlineData("a b", "v")]
    [InlineData("a:b", "v")]
    [InlineData("é", "v")]
    [InlineData("x\r\ny", "v")]
    [InlineData("content-type", "v")]
    [InlineData("Content-Length", "v")]
    [InlineData("CONTENT-ENCODING", "v")]
    [InlineData("Transfer-Encoding", "v")]
    [InlineData("Trailer", "v")]
    [InlineData("te", "v")]
    [InlineData("Connection", "v")]
    [InlineData("Keep-Alive", "v")]
    [InlineData("Upgrade", "v")]
    [InlineData("WWW-Authenticate", "v")]
    [InlineData("Retry-After", "v")]
    [InlineData("X-A", null)]
    [InlineData("X-A", "")]
    [InlineData("X-A", " secret")]
    [InlineData("X-A", "secret ")]
    [InlineData("X-A", "\tsecret")]
    [InlineData("X-A", "secret\r\nSet-Cookie: a=b")]
    [InlineData("X-A", "secret\0")]
    [InlineData("X-A", "sécret")]
    public void A_bad_entry_is_refused(string name, string? value)
    {
        var configured = new Dictionary<string, string> { [name] = value! };

        var refused = Assert.Throws<InvalidOperationException>(() => ResponseHeaderSet.Snapshot(configured));

        Assert.Contains("'" + McpWire.J(name) + "'", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-209 AC6] a refused entry leaves no endpoint mapped")]
    public async Task A_refused_entry_maps_nothing()
    {
        await using var host = await Start(
            app =>
            {
                var refused = Assert.Throws<InvalidOperationException>(() => Map(app));

                Assert.Contains("'Retry-After'", refused.Message, StringComparison.Ordinal);
                Assert.Empty(((IEndpointRouteBuilder)app).DataSources);

                app.Services.GetRequiredService<ApiLiteOptions>().ResponseHeaders.Remove("Retry-After");
                Map(app);

                Assert.NotEmpty(((IEndpointRouteBuilder)app).DataSources);
            },
            ("Retry-After", "1"));
    }

    [Fact(DisplayName = "[APIL-209 AC4] a value holding a tab inside is sent, and a change after "
        + "mapping has no effect")]
    public async Task The_entries_are_read_once()
    {
        await using var host = await Start(("X-Host-Tag", "a\tb"));
        host.Services.GetRequiredService<ApiLiteOptions>().ResponseHeaders["X-Second"] = "late";

        using var response = await Send(host, Request(HttpMethod.Get, "/api/status/409"));

        Assert.Single(Values(response, "X-Host-Tag"));
        Assert.Empty(Values(response, "X-Second"));
    }
}
