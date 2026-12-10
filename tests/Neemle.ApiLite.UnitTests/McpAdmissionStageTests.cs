using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 (OQ-013): an MCP tool call runs the admission stage, and a stage that refuses without answering is answered
// 403.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpAdmissionStageTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static (Answer Answer, DefaultHttpContext Http, MemoryStream Body) Refused(
        string tool, Action<HttpContext>? stage, string? caller = null, string arguments = "{}")
    {
        Reset();
        var http = new DefaultHttpContext();
        var body = new MemoryStream();
        http.Response.Body = body;
        StageAnswer = ctx => { stage?.Invoke(ctx); return false; };
        var answer = CallOn(DeclaredFixture, tool, arguments, caller, new Setup(http));
        Assert.Equal(0, McpSecurityFixtures.Ran);
        return (answer, http, body);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] a stage that refuses and writes nothing is answered with the "
        + "Forbidden tool error, not the tool's Mask, and the action, the permission and nothing after the stage run")]
    public void A_silent_refusal_is_the_forbidden_tool_error()
    {
        var (answer, _, _) = Refused("mixed.perm", null, User.ToString());

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Empty(Asked);
        Assert.Equal(["stage"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] a masked tool shows 'Forbidden' for a stage refusal, never "
        + "its Mask: the stage is a gate, reached before any row")]
    public void A_stage_refusal_is_not_masked()
    {
        var (answer, _, _) = Refused("open.ping", null);

        Assert.Equal("Forbidden", answer.Text);
        Assert.DoesNotContain("Masked answer", answer.Wire, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] a stage that answered with its own status leaves that status "
        + "and writes nothing over it")]
    public void A_stage_status_is_left_as_it_is()
    {
        var (answer, http, body) = Refused(
            "open.ping", ctx => ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests);

        Assert.Equal("", answer.Wire);
        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal(0, body.Length);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013][F08] a stage that left the response started is left alone: "
        + "nothing is appended and the action did not run")]
    public void A_started_response_is_left_alone()
    {
        Reset();
        var http = new DefaultHttpContext();
        http.Features.Set<IHttpResponseFeature>(new Started());
        StageAnswer = _ => false;

        var answer = CallOn(DeclaredFixture, "open.ping", "{}", null, new Setup(http));

        Assert.Equal("", answer.Wire);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    private sealed class Started : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] a stage that wrote its own body leaves it untouched")]
    public void A_stage_body_is_left_as_it_is()
    {
        var (answer, _, body) = Refused("open.ping", ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.Body.Write("stage said no"u8);
        });

        Assert.Equal("", answer.Wire);
        Assert.Equal("stage said no", System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] a stage that sets only a header does not count as having "
        + "answered: the Forbidden tool error, the header kept")]
    public void A_header_alone_is_not_an_answer()
    {
        var (answer, http, _) = Refused("open.ping", ctx => ctx.Response.Headers["Retry-After"] = "30");

        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("30", http.Response.Headers["Retry-After"].ToString());
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] with no HTTP context the library cannot hand a stage answer "
        + "to the caller: the refusal is always the Forbidden tool error")]
    public void A_detached_refusal_is_always_the_tool_error()
    {
        Reset();
        StageAnswer = ctx => { ctx.Response.StatusCode = 429; return false; };

        var answer = CallOn(DeclaredFixture, "open.ping", "{}", null);

        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] an admitting stage changes nothing, and a host that "
        + "registers no stage is open")]
    public void An_admitting_stage_runs_the_tool()
    {
        Reset();
        var withStage = CallOn(DeclaredFixture, "open.ping", "{}", null, new Setup(new DefaultHttpContext()));
        var withoutStage = CallOn(DeclaredFixture, "open.ping", "{}", null, new Setup(Stage: false));

        Assert.False(withStage.IsError, withStage.Wire);
        Assert.False(withoutStage.IsError, withoutStage.Wire);
        Assert.Equal(2, McpSecurityFixtures.Ran);
        Assert.Equal(["stage", "action", "action"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] authentication is answered before the stage: an anonymous "
        + "caller of a private tool never reaches it")]
    public void Authentication_precedes_the_stage()
    {
        var (answer, _, _) = Refused("mixed.auth", null);

        Assert.Equal("Unauthorized", answer.Text);
        Assert.Empty(Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] the model access is answered before the stage, the "
        + "stage before the permission")]
    public void The_stage_sits_between_tenancy_and_permission()
    {
        Reset();
        CanTenant = false;
        var first = CallOn(DeclaredFixture, "tenant.perm", $$"""{"tenantId":"{{TenantA}}"}""", User.ToString());
        Assert.Equal("Forbidden", first.Text);
        Assert.Equal(["access"], Order);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Empty(Asked);

        var (second, _, _) = Refused("tenant.perm", null, User.ToString(), $$"""{"tenantId":"{{TenantA}}"}""");
        Assert.Equal("Forbidden", second.Text);
        Assert.Equal(["access", "stage"], Order);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] tools/list and initialize do not run the stage; only a tool call does")]
    public async Task Other_methods_do_not_run_the_stage()
    {
        Reset();
        var services = new ServiceCollection().AddSingleton<IAdmissionStage, Stage>().BuildServiceProvider();
        var host = DeclaredFixture.Registration.Create(services);
        foreach (var method in new[] { "tools/list", "initialize", "ping" })
        {
            using var request = JsonDocument.Parse($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}""");
            var wire = await host.AnswerAsync(
                method, request.RootElement.Clone(), "1", new McpCaller(null), services, new ApiLiteOptions());
            Assert.Contains("\"result\"", wire, StringComparison.Ordinal);
        }

        Assert.Empty(Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27][OQ-013] an empty answer writes nothing over the response the stage made")]
    public async Task An_empty_answer_writes_nothing()
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream("""{"jsonrpc":"2.0","id":1,"method":"tools/call"}"""u8.ToArray());
        http.Response.Body = new MemoryStream();
        http.Response.StatusCode = 429;

        var result = await McpJsonRpc.ServeAsync(http, (_, _, _) => Task.FromResult(""));
        await result.ExecuteAsync(http);

        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal(0, ((MemoryStream)http.Response.Body).Length);
    }

    [Fact(DisplayName = "[APIL-27] AddApiLite registers the HTTP context accessor an MCP call reaches its "
        + "request through")]
    public void AddApiLite_registers_the_accessor()
    {
        var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();

        Assert.NotNull(provider.GetService<IHttpContextAccessor>());
    }
}
