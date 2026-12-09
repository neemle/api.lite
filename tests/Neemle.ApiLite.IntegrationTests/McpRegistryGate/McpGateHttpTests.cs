using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class McpGateHttpTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Call =
        """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"rt.tool","arguments":{}}}""";

    private sealed class EmptyHost : McpHost;

    private sealed class Answering : IAdmissionStage
    {
        public ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return ValueTask.FromResult(false);
        }
    }

    private sealed class Silent : IAdmissionStage
    {
        public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(false);
    }

    private sealed record Served(int Status, string Body, int Ran);

    private static async Task<Served> ServeAsync(
        Action<IServiceCollection> configure, McpToolAccess access, string? user)
    {
        var ran = 0;
        await using var host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                configure(services);
                services.AddApiLite();
            },
            routes => McpEndpoint.Map(
                routes, new("apil80.http", nameof(EmptyHost), _ => new EmptyHost()), new ApiLiteOptions()));
        host.Services.GetRequiredService<IMcpToolRegistry>().Add(new McpRuntimeTool(
            new McpToolSpec("rt.tool", "runtime", []), null, new McpToolSecurity(access),
            call =>
            {
                ran++;
                return Task.FromResult(McpWire.ToolText(call.RpcId, "ran"));
            }));
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(Call, Encoding.UTF8, "application/json"),
        };
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        using var response = await client.SendAsync(request);
        return new Served((int)response.StatusCode, await response.Content.ReadAsStringAsync(), ran);
    }

    private static string Text(Served served)
    {
        using var document = JsonDocument.Parse(served.Body);
        return document.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    [Theory(DisplayName = "[SEC][UC-047] over HTTP an anonymous call of a protected runtime tool is the Unauthorized "
                          + "tool error of a generated protected tool and its handler is not run")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_anonymous_call_is_unauthorized(bool permission)
    {
        var access = permission ? McpToolAccess.Permission("things.read") : McpToolAccess.Authenticated;

        var authorizer = new EndpointRuntimeHarness.StubAuthorizer(true);

        var served = await ServeAsync(services => services.AddSingleton<IAuthorizer>(authorizer), access, null);

        Assert.Equal(200, served.Status);
        Assert.Equal(ApiHelpers.UnauthorizedText, Text(served));
        Assert.Contains("\"kind\":\"forbidden\"", served.Body);
        Assert.Equal(0, served.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-047] over HTTP a signed-in caller reaches a protected runtime tool when the "
                          + "authorizer grants and is Forbidden when it denies")]
    [InlineData(true, "ran", 1)]
    [InlineData(false, "Forbidden", 0)]
    public async Task A_signed_in_call_follows_the_authorizer(bool granted, string text, int ran)
    {
        var served = await ServeAsync(
            services =>
            {
                services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
                services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(granted));
            },
            McpToolAccess.Permission("things.read"), User);

        Assert.Equal(200, served.Status);
        Assert.Equal(text, Text(served));
        Assert.Equal(ran, served.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-047] over HTTP an admission stage that answers the response itself is left "
                        + "alone: its status stands, nothing is written over it and the handler is not run")]
    public async Task A_stage_that_answers_is_left_alone()
    {
        var served = await ServeAsync(
            services => services.AddSingleton<IAdmissionStage, Answering>(), McpToolAccess.Public, null);

        Assert.Equal(429, served.Status);
        Assert.Equal("", served.Body);
        Assert.Equal(0, served.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-047] over HTTP an admission stage that refuses and writes nothing is the "
                        + "Forbidden tool error")]
    public async Task A_silent_stage_is_forbidden()
    {
        var served = await ServeAsync(
            services => services.AddSingleton<IAdmissionStage, Silent>(), McpToolAccess.Public, null);

        Assert.Equal(200, served.Status);
        Assert.Equal(ApiHelpers.ForbiddenText, Text(served));
        Assert.Equal(0, served.Ran);
    }
}
