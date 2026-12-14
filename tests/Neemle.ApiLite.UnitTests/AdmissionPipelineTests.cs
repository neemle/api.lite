using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (§803 round 2, F05 and F06): the admission stage through a real Kestrel pipeline, on REST and on MCP. A
// stage that refuses without writing is answered 403 / the Forbidden tool error; one that answered keeps its answer;
// and the stage is handed the request it belongs to, not a bare context. (MapApiLite itself cannot run in this
// process: the registry it maps is process-wide and holds every fixture the other tests loaded. The routes are mapped
// the way it maps them: the generated module's endpoints, and the /mcp POST through McpJsonRpc.ServeAsync.)
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class AdmissionPipelineTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace AdmissionPipe;

        public static class Reached { public static int Count; }

        [ApiController("pipe")]
        public class PipeController
        {
            [Get("open")]
            public Task<IResult> Open()
            {
                Reached.Count++;
                return Task.FromResult(Results.Text("ran", "text/plain"));
            }
        }
        """;

    private static readonly Lazy<System.Reflection.Assembly> Loaded = new(() => Build("AdmissionPipe", Source).Load());

    // What the stage saw of the request it was handed, and what it does about it, chosen by the X-Case header.
    private sealed class PipeStage : IAdmissionStage
    {
        public readonly List<string> Seen = [];

        public async ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            Seen.Add($"{ctx.Request.Method} {ctx.Request.Path}|{ctx.Request.Headers["X-Probe"]}");
            switch (ctx.Request.Headers["X-Case"].ToString())
            {
                case "silent":
                    return false;
                case "header":
                    ctx.Response.Headers["X-Stage"] = "set";
                    return false;
                case "status":
                    ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    return false;
                case "body":
                    await ctx.Response.WriteAsync("stage body");
                    return false;
                default:
                    return true;
            }
        }
    }

    private sealed class FixedAuthenticator : IAuthenticator
    {
        // The X-User header 'none' is a caller the authenticator does not know.
        public string? Authenticate(HttpContext ctx) => ctx.Request.Headers["X-User"] == "none" ? null : User;
    }

    private static async Task<T> WithHost<T>(Func<HttpClient, PipeStage, Task<T>> act)
    {
        McpSecurityFixtures.Reset();
        ResetRest();
        var stage = new PipeStage();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddApiLite();
        builder.Services.AddSingleton<IAdmissionStage>(stage);
        builder.Services.AddSingleton<IAuthenticator, FixedAuthenticator>();
        builder.Services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
        builder.Services.AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>();
        builder.Services.AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>();
        builder.Services.AddSingleton<McpSecurityFixtures.DeclaredAccess>();
        builder.Services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
        await using var app = builder.Build();

        var endpoints = Loaded.Value.GetTypes()
            .Single(t => t.Namespace == "Neemle.ApiLite.Generated"
                && t.Name.EndsWith("Endpoints", StringComparison.Ordinal));
        endpoints.GetMethod("MapApi", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [app]);
        var registration = McpSecurityHarness.DeclaredFixture.Registration;
        var options = new ApiLiteOptions();
        RequestDelegate serve = ctx => ServeMcp(ctx, registration, options);
        app.MapPost("/mcp", serve);
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        try { return await act(client, stage); }
        finally { await app.StopAsync(); }
    }

    // What MapApiLite's /mcp route does: the authenticator names the caller, and the host answers the JSON-RPC call.
    private static async Task ServeMcp(
        HttpContext ctx, ApiLiteMcpHostRegistration registration, ApiLiteOptions options)
    {
        var services = ctx.RequestServices;
        var caller = new McpCaller(services.GetRequiredService<IAuthenticator>().Authenticate(ctx));
        var result = await McpJsonRpc.ServeAsync(ctx, (method, root, id) =>
            registration.Create(services).AnswerAsync(method, root, id, caller, services, options));
        await result.ExecuteAsync(ctx);
    }

    // How many times the REST action itself ran, read from the generated assembly's own counter.
    private static int RestRan() =>
        (int)Loaded.Value.GetType("AdmissionPipe.Reached")!.GetField("Count")!.GetValue(null)!;

    private static void ResetRest() =>
        Loaded.Value.GetType("AdmissionPipe.Reached")!.GetField("Count")!.SetValue(null, 0);

    private static Task<HttpResponseMessage> Rest(HttpClient client, string scenario)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/pipe/open");
        request.Headers.Add("X-Case", scenario);
        request.Headers.Add("X-Probe", "rest-probe");
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> Mcp(
        HttpClient client, string scenario, string tool = "open.ping", bool anonymous = false)
    {
        var json = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"TOOL","arguments":{}}}"""
            .Replace("TOOL", tool, StringComparison.Ordinal);
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Case", scenario);
        request.Headers.Add("X-Probe", "mcp-probe");
        if (anonymous) request.Headers.Add("X-User", "none");
        return client.SendAsync(request);
    }

    private static async Task<(int Status, string Body)> Read(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F05][R2-F06][R3-F16] REST through Kestrel: a stage that refuses without "
        + "writing, or only sets a header, is answered 403; the action did not run; the stage was handed this request "
        + "(MapApiLite itself cannot run in this process: see the class comment)")]
    public async Task REST_refusal_without_an_answer_is_403()
    {
        var (silent, header, seen, ran) = await WithHost(async (client, stage) =>
            (await Read(Rest(client, "silent")), await Read(Rest(client, "header")), stage.Seen.ToArray(), RestRan()));

        Assert.Equal((403, """{"error":"Forbidden"}"""), silent);
        Assert.Equal((403, """{"error":"Forbidden"}"""), header);
        Assert.Equal(["GET /api/v1/pipe/open|rest-probe", "GET /api/v1/pipe/open|rest-probe"], seen);
        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F05][R3-F16] REST through Kestrel: a stage that answered (a status, a body) "
        + "keeps its answer and the action did not run; an admitting stage lets the action run once")]
    public async Task REST_stage_answers_are_left_alone()
    {
        var (status, body, before, admitted, after) = await WithHost(async (client, _) =>
        {
            var status = await Read(Rest(client, "status"));
            var body = await Read(Rest(client, "body"));
            var before = RestRan();
            return (status, body, before, await Read(Rest(client, "admit")), RestRan());
        });

        Assert.Equal((429, ""), status);
        Assert.Equal((200, "stage body"), body);
        Assert.Equal(0, before);
        Assert.Equal((200, "ran"), admitted);
        Assert.Equal(1, after);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F05][R2-F06][R3-F16] MCP through Kestrel: a stage that refuses without "
        + "writing is the Forbidden tool error and the tool did not run; the stage was handed the /mcp request, "
        + "through the accessor")]
    public async Task MCP_refusal_without_an_answer_is_a_tool_error()
    {
        var (silent, header, seen, ran) = await WithHost(async (client, stage) =>
            (await Read(Mcp(client, "silent")), await Read(Mcp(client, "header")), stage.Seen.ToArray(),
                McpSecurityFixtures.Ran));

        foreach (var (status, body) in new[] { silent, header })
        {
            Assert.Equal(200, status);
            Assert.Equal("Forbidden", McpSecurityHarness.Read(body).Text);
            Assert.True(McpSecurityHarness.Read(body).IsError, body);
        }

        Assert.Equal(["POST /mcp|mcp-probe", "POST /mcp|mcp-probe"], seen);
        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F05][R3-F16] MCP through Kestrel: a stage that answered keeps its answer "
        + "and the tool did not run; an admitting stage lets the tool run once")]
    public async Task MCP_stage_answers_are_left_alone()
    {
        var (status, body, before, admitted, after) = await WithHost(async (client, _) =>
        {
            var status = await Read(Mcp(client, "status"));
            var body = await Read(Mcp(client, "body"));
            var before = McpSecurityFixtures.Ran;
            return (status, body, before, await Read(Mcp(client, "admit")), McpSecurityFixtures.Ran);
        });

        Assert.Equal((429, ""), status);
        Assert.Equal((200, "stage body"), body);
        Assert.Equal(0, before);
        Assert.Equal(200, admitted.Item1);
        Assert.False(McpSecurityHarness.Read(admitted.Item2).IsError, admitted.Item2);
        Assert.Equal(1, after);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R3-F15][R4-F11] MCP through Kestrel: a private tool refuses an unknown "
        + "caller 'Unauthorized' before the stage is asked; a known caller is then refused by a silent stage; an "
        + "admitting stage lets the tool run once")]
    public async Task MCP_private_tool_meets_authentication_then_the_stage()
    {
        var (anonymous, seenAnonymous, ranAnonymous, refused, seenRefused, ranRefused, admitted, ranAdmitted) =
            await WithHost(async (client, stage) =>
            {
                var anonymous = await Read(Mcp(client, "admit", "mixed.auth", anonymous: true));
                var seenAnonymous = stage.Seen.Count;
                var ranAnonymous = McpSecurityFixtures.Ran;
                var refused = await Read(Mcp(client, "silent", "mixed.auth"));
                var seenRefused = stage.Seen.Count;
                var ranRefused = McpSecurityFixtures.Ran;
                return (anonymous, seenAnonymous, ranAnonymous, refused, seenRefused, ranRefused,
                    await Read(Mcp(client, "admit", "mixed.auth")), McpSecurityFixtures.Ran);
            });

        Assert.Equal("Unauthorized", McpSecurityHarness.Read(anonymous.Body).Text);
        Assert.Equal(0, seenAnonymous);
        Assert.Equal(0, ranAnonymous);
        Assert.Equal("Forbidden", McpSecurityHarness.Read(refused.Body).Text);
        Assert.Equal(1, seenRefused);
        Assert.Equal(0, ranRefused);
        Assert.False(McpSecurityHarness.Read(admitted.Body).IsError, admitted.Body);
        Assert.Equal(1, ranAdmitted);
    }
}
