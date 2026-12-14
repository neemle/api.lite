using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (OQ-005), through the emitted endpoint: a stage that refuses without answering is answered 403.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class AdmissionRefusalRestTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "adm.read")]

        namespace AdmissionRest;

        public static class Reached { public static int Count; }

        [ApiController("adm")]
        public class AdmissionController
        {
            [Get("open")]
            public Task<IResult> Open() { Reached.Count++; return Task.FromResult(Results.Text("ran", "text/plain")); }

            [Get("guarded")]
            [RequirePermission("adm.read")]
            public Task<IResult> Guarded()
            {
                Reached.Count++;
                return Task.FromResult(Results.Text("ran", "text/plain"));
            }
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("AdmissionRest", Source));

    private sealed class Refusing(Action<HttpContext>? act) : IAdmissionStage
    {
        public int Asked;

        public ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            Asked++;
            act?.Invoke(ctx);
            return ValueTask.FromResult(false);
        }
    }

    private sealed class Started : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private static async Task<(Captured Result, int Ran, RecordingAuthorizer Authorizer, Refusing Stage)> Invoke(
        string route, Action<HttpContext>? act, string? user = "11111111-1111-1111-1111-111111111111",
        Action<HttpContext>? prepare = null)
    {
        var assembly = Generated.Value.Load();
        var reached = assembly.GetType("AdmissionRest.Reached")!.GetField("Count")!;
        reached.SetValue(null, 0);
        var stage = new Refusing(act);
        var authorizer = new RecordingAuthorizer(granted: true);
        var services = BaseServices(user);
        services.AddSingleton<IAdmissionStage>(stage);
        services.AddSingleton<IAuthorizer>(authorizer);
        var provider = services.BuildServiceProvider();
        var endpoint = EndpointFor(assembly, route, provider, expectedCount: 2);

        var result = await InvokeAsync(endpoint, provider, new Dictionary<string, string>(), prepare);
        return (result, (int)reached.GetValue(null)!, authorizer, stage);
    }

    private const string Open = "/api/v1/adm/open";
    private const string Guarded = "/api/v1/adm/guarded";

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] a stage that refuses and wrote nothing is answered 403 "
        + "{\"error\":\"Forbidden\"}; the action and the permission check do not run")]
    public async Task A_silent_refusal_is_a_403()
    {
        var (result, ran, authorizer, stage) = await Invoke(Guarded, null);

        Assert.Equal(403, result.StatusCode);
        Assert.Equal("{\"error\":\"Forbidden\"}", result.Text);
        Assert.Equal(0, ran);
        Assert.Empty(authorizer.Calls);
        Assert.Equal(1, stage.Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] a stage that wrote a 401 and a body leaves both exactly as written")]
    public async Task A_stage_body_and_status_are_left()
    {
        var (result, ran, _, _) = await Invoke(Open, ctx =>
        {
            ctx.Response.StatusCode = 401;
            ctx.Response.Body.Write("stage denied"u8);
        });

        Assert.Equal(401, result.StatusCode);
        Assert.Equal("stage denied", result.Text);
        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] a stage that set 429 and no body keeps the 429")]
    public async Task A_stage_status_is_kept()
    {
        var (result, ran, _, _) = await Invoke(Open, ctx => ctx.Response.StatusCode = 429);

        Assert.Equal(0, ran);
        Assert.Equal(429, result.StatusCode);
        Assert.Equal("", result.Text);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] a refusal after the response has started throws nothing and "
        + "appends nothing")]
    public async Task A_started_response_is_not_touched()
    {
        var (result, ran, _, _) = await Invoke(
            Open, null, prepare: ctx => ctx.Features.Set<IHttpResponseFeature>(new Started()));

        Assert.Equal("", result.Text);
        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] a refusal that set only a header is still answered 403, with "
        + "the header")]
    public async Task A_header_alone_is_answered_403()
    {
        HttpContext? seen = null;
        var (result, ran, _, _) = await Invoke(
            Open, ctx => { seen = ctx; ctx.Response.Headers["Retry-After"] = "9"; });

        Assert.Equal(0, ran);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal("9", seen!.Response.Headers["Retry-After"].ToString());
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] authentication is answered 401 before the stage is asked")]
    public async Task Authentication_precedes_the_stage()
    {
        var (result, _, _, stage) = await Invoke(Guarded, null, user: null);

        Assert.Equal(401, result.StatusCode);
        Assert.Equal(0, stage.Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-005] an admitting stage changes nothing, and the default stage "
        + "never refuses")]
    public async Task An_admitting_stage_runs_the_action()
    {
        var assembly = Generated.Value.Load();
        var provider = BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointFor(assembly, Open, provider, expectedCount: 2);

        var result = await InvokeAsync(endpoint, provider, new Dictionary<string, string>());

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("ran", result.Text);
        Assert.True(await new OpenAdmissionStage().AdmitAsync(new DefaultHttpContext()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] one stage instance gates both surfaces: the REST endpoint "
        + "and the MCP tool ask the same object")]
    public async Task One_stage_gates_both_surfaces()
    {
        McpSecurityFixtures.Reset();
        var stage = new McpSecurityFixtures.Stage();
        var assembly = Generated.Value.Load();
        var services = BaseServices(null);
        services.AddSingleton<IAdmissionStage>(stage);
        var provider = services.BuildServiceProvider();

        var endpoint = EndpointFor(assembly, Open, provider, expectedCount: 2);
        await InvokeAsync(endpoint, provider, new Dictionary<string, string>());
        McpSecurityHarness.CallOn(
            McpSecurityHarness.DeclaredFixture, "open.ping", "{}", null,
            new McpSecurityHarness.Setup(new DefaultHttpContext(), Instance: stage));

        Assert.Equal(2, McpSecurityFixtures.Order.Count(x => x == "stage"));
    }
}
