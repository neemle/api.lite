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

        var reply = await Post(user: null, body);

        Assert.Equal(401, reply.Status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Text);
        Assert.Equal(0, Volatile.Read(ref created));
        Assert.Equal(0, reply.Reads);
    }

    [Fact(DisplayName = "[SEC][UC-008] an accepted caller is served: initialize answers the protocol version, so the "
                        + "401 above is the authenticator's verdict and not an endpoint that refuses everything")]
    public async Task An_accepted_caller_is_served()
    {
        Interlocked.Exchange(ref created, 0);

        var reply = await Post(user: "44444444-4444-4444-4444-444444444444", Initialize);

        Assert.Equal(200, reply.Status);
        Assert.True(reply.Reads > 0);
        using var doc = JsonDocument.Parse(reply.Text);
        Assert.Equal("2025-06-18", doc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal(1, Volatile.Read(ref created));
    }

    public static TheoryData<string?> NotJson => new()
    {
        "text/plain",
        "application/x-www-form-urlencoded",
        "multipart/form-data; boundary=x",
        "application/jsonp",
        "text/plain,application/json",
        "application/json,text/plain",
        "application/json, text/plain",
        "text/plain; application/json",
        "",
        null,
    };

    [Theory(DisplayName = "[SEC][UC-008] a body that is not declared JSON (a form, text/plain, a conflicting value, "
                          + "none) from an accepted caller is refused 415 before it is read, and the MCP host is "
                          + "never created")]
    [MemberData(nameof(NotJson))]
    public async Task A_non_json_content_type_is_refused_before_the_body_is_read(string? contentType)
    {
        Interlocked.Exchange(ref created, 0);

        var reply = await Post(Caller, Initialize, contentType);

        Assert.Equal(415, reply.Status);
        Assert.Equal("{\"error\":\"request body must be JSON\"}", reply.Text);
        Assert.Equal(0, Volatile.Read(ref created));
        Assert.Equal(0, reply.Reads);
    }

    [Theory(DisplayName = "[SEC][UC-008] JSON content types (a charset parameter, an +json suffix) are served, so the "
                          + "415 above is the content-type check")]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/vnd.api+json")]
    public async Task A_json_content_type_is_served(string contentType)
    {
        Interlocked.Exchange(ref created, 0);

        var reply = await Post(Caller, Initialize, contentType);

        Assert.Equal(200, reply.Status);
        Assert.Equal(1, Volatile.Read(ref created));
        using var doc = JsonDocument.Parse(reply.Text);
        Assert.Equal("2025-06-18", doc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    public static TheoryData<string> OtherBodies => new()
    {
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
        "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]",
        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}",
    };

    [Theory(DisplayName = "[SEC][UC-008] a notification, a batch and tools/list sent as text/plain by an accepted "
                          + "caller are refused 415 before they are read, like any other body")]
    [MemberData(nameof(OtherBodies))]
    public async Task Every_kind_of_body_needs_a_json_content_type(string body)
    {
        Interlocked.Exchange(ref created, 0);

        var reply = await Post(Caller, body, "text/plain");

        Assert.Equal(415, reply.Status);
        Assert.Equal(0, reply.Reads);
        Assert.Equal(0, Volatile.Read(ref created));
    }

    [Fact(DisplayName = "[SEC][UC-008] authentication comes before the content-type check: a rejected caller sending "
                        + "text/plain is answered 401, never 415, so the answer is no oracle for the media type")]
    public async Task Authentication_precedes_the_content_type_check()
    {
        var reply = await Post(user: null, Initialize, "text/plain");

        Assert.Equal(401, reply.Status);
        Assert.Equal(0, reply.Reads);
    }

    [Fact(DisplayName = "[SEC][UC-008] an authenticator that fails does not admit the caller to /mcp: the failure "
                        + "propagates, the body is not read and the MCP host is not created")]
    public async Task A_failing_authenticator_never_admits_to_mcp()
    {
        Interlocked.Exchange(ref created, 0);
        var body = new SecFragmentedStream(Encoding.UTF8.GetBytes(Initialize), 1024);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Post(user: null, Initialize, "application/json", new SecThrowingAuthenticator(), body));

        Assert.Equal(0, body.Reads);
        Assert.Equal(0, Volatile.Read(ref created));
    }

    private const string Caller = "44444444-4444-4444-4444-444444444444";

    private sealed record Reply(int Status, string Text, int Reads);

    private static Task<Reply> Post(
        string? user, string body, string? contentType = "application/json", IAuthenticator? authenticator = null,
        SecFragmentedStream? stream = null) =>
        Send(authenticator ?? new FixedAuthenticator(user), contentType,
            stream ?? new SecFragmentedStream(Encoding.UTF8.GetBytes(body), 1024));

    private static async Task<Reply> Send(IAuthenticator authenticator, string? contentType, SecFragmentedStream body)
    {
        ApiLiteRegistry.RegisterMcpHost(new ApiLiteMcpHostRegistration(
            "SecProbe.McpEndpoint", "ProbeHost", _ =>
            {
                Interlocked.Increment(ref created);
                return new ProbeHost();
            }));
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite();
        services.AddSingleton(authenticator);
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
        if (contentType is not null) ctx.Request.ContentType = contentType;
        ctx.Request.Body = body;
        var response = new MemoryStream();
        ctx.Response.Body = response;
        await endpoint.RequestDelegate!(ctx);
        return new Reply(ctx.Response.StatusCode, Encoding.UTF8.GetString(response.ToArray()), body.Reads);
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
