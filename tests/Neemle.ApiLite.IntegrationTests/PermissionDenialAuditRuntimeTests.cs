using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PermissionDenialAuditRuntimeTests
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid RuleId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Theory]
    [InlineData("/api/v1/tenants/{tenantId}/automation-rules", "create", false)]
    [InlineData("/api/v1/tenants/{tenantId}/automation-rules/{ruleId}", "delete", true)]
    public async Task Permission_denial_records_exactly_one_descriptor_and_then_returns_the_shared_403(
        string route, string attempted, bool hasEntityId)
    {
        var run = await Invoke(route, authenticated: true, tenantGranted: true, permissionGranted: false);

        var audit = Assert.Single(run.Auditor.Rows);
        Assert.Equal(UserId, audit.ActorUserId);
        Assert.Equal(TenantId, audit.TenantId);
        Assert.Null(audit.ScopeId);
        Assert.Equal("automation_rule", audit.EntityType);
        Assert.Equal(hasEntityId ? RuleId : Guid.Empty, audit.EntityId);
        Assert.Equal(attempted, audit.Attempted);
        Assert.Equal(["authenticate", "tenant", "permission", "audit"], run.Trace);
        Assert.Equal(403, run.StatusCode);
        Assert.Equal("{\"error\":\"Forbidden\"}", run.Body);
        Assert.DoesNotContain("handler-ran", run.Body);
    }

    [Fact]
    public async Task Authentication_and_outer_tenant_denials_never_emit_permission_audits()
    {
        var unauthenticated = await Invoke(CreateRoute, authenticated: false, tenantGranted: true, permissionGranted: false);
        Assert.Empty(unauthenticated.Auditor.Rows);
        Assert.Equal(["authenticate"], unauthenticated.Trace);
        Assert.Equal(401, unauthenticated.StatusCode);

        var wrongTenant = await Invoke(CreateRoute, authenticated: true, tenantGranted: false, permissionGranted: false);
        Assert.Empty(wrongTenant.Auditor.Rows);
        Assert.Equal(["authenticate", "tenant"], wrongTenant.Trace);
        Assert.Equal(403, wrongTenant.StatusCode);
    }

    [Fact]
    public async Task Permission_grant_reaches_the_handler_without_a_denial_audit()
    {
        var run = await Invoke(CreateRoute, authenticated: true, tenantGranted: true, permissionGranted: true);

        Assert.Empty(run.Auditor.Rows);
        Assert.Equal(["authenticate", "tenant", "permission"], run.Trace);
        Assert.Equal(200, run.StatusCode);
        Assert.Equal("handler-ran", run.Body);
    }

    [Fact]
    public async Task Asynchronous_audit_sink_fault_propagates_and_no_403_is_written()
    {
        var observation = new InvocationObservation();
        var auditStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var auditCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var invocation = Invoke(DeleteRoute, authenticated: true, tenantGranted: true, permissionGranted: false,
            auditStarted: auditStarted, auditCompletion: auditCompletion.Task, observation: observation);

        await auditStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(invocation.IsCompleted);
        Assert.NotNull(observation.Context);
        Assert.Equal(200, observation.Context!.Response.StatusCode);
        Assert.NotNull(observation.Body);
        Assert.Empty(observation.Body!.ToArray());

        auditCompletion.SetException(new InvalidOperationException("audit-fault"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => invocation);

        Assert.Equal("audit-fault", error.Message);
        Assert.Equal(200, observation.Context!.Response.StatusCode);
        Assert.Empty(observation.Body!.ToArray());
    }

    private static readonly Lazy<Assembly> Loaded = new(() =>
        Build("AuditRuntimeHarness", HarnessSource,
            declarations: TenantDeclarations.Access + TenantDeclarations.DenialAudit).Load());

    private static async Task<Run> Invoke(
        string route, bool authenticated, bool tenantGranted, bool permissionGranted,
        TaskCompletionSource<bool>? auditStarted = null, Task? auditCompletion = null,
        InvocationObservation? observation = null)
    {
        var trace = new List<string>();
        var auditor = new RecordingAudit(trace, auditStarted, auditCompletion);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting();
        services.AddSingleton<IAdmissionStage, OpenAdmissionStage>();
        services.AddSingleton<IAuthenticator>(new RecordingAuthenticator(trace, authenticated));
        services.AddSingleton<IAuthorizer>(new TracingAuthorizer(trace, permissionGranted));
        services.AddSingleton<ITenantAccess>(new RecordingAccess(trace, tenantGranted));
        services.AddSingleton<IPermissionDenialAudit>(auditor);
        var provider = services.BuildServiceProvider();

        var endpoint = Endpoints(Loaded.Value, provider).Single(e => e.RoutePattern.RawText == route);

        var ctx = new DefaultHttpContext { RequestServices = provider };
        ctx.Request.RouteValues["tenantId"] = TenantId.ToString();
        ctx.Request.RouteValues["ruleId"] = RuleId.ToString();
        using var body = new MemoryStream();
        ctx.Response.Body = body;
        if (observation is not null)
        {
            observation.Context = ctx;
            observation.Body = body;
        }
        await endpoint.RequestDelegate!(ctx);
        return new Run(ctx.Response.StatusCode, System.Text.Encoding.UTF8.GetString(body.ToArray()), auditor, trace);
    }

    private sealed record Run(int StatusCode, string Body, RecordingAudit Auditor, List<string> Trace);

    private sealed class InvocationObservation
    {
        public DefaultHttpContext? Context { get; set; }
        public MemoryStream? Body { get; set; }
    }

    private sealed class RecordingAuthenticator(List<string> trace, bool authenticated) : IAuthenticator
    {
        public string? Authenticate(HttpContext context)
        {
            trace.Add("authenticate");
            return authenticated ? UserId.ToString() : null;
        }
    }

    private sealed class TracingAuthorizer(List<string> trace, bool granted) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            trace.Add("permission");
            Assert.Equal("automation.manage_tenant", permission);
            return Task.FromResult(granted);
        }
    }

    private sealed class RecordingAudit(
        List<string> trace, TaskCompletionSource<bool>? started, Task? completion) : IPermissionDenialAudit
    {
        public List<PermissionDenialAudit> Rows { get; } = [];

        public Task RecordAsync(PermissionDenialAudit audit)
        {
            trace.Add("audit");
            Rows.Add(audit);
            started?.TrySetResult(true);
            return completion ?? Task.CompletedTask;
        }
    }

    private sealed class RecordingAccess(List<string> trace, bool granted) : ITenantAccess
    {
        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId)
        {
            trace.Add("tenant");
            Assert.Equal(TenantId, tenantId);
            return Task.FromResult(granted);
        }

        public Task<bool> CanAccessScope(Guid u, Guid p) => throw new NotSupportedException();
        public Task<Guid?> ScopeTenantId(Guid p) => throw new NotSupportedException();
        public Task<bool> HasPermission(Guid u, Guid w, string p) => throw new NotSupportedException();
        public Task<bool> IsTenantMember(Guid u, Guid w) => throw new NotSupportedException();
        public Task<Guid?> TenantOwner(Guid id) => throw new NotSupportedException();
        public Task<bool> CanMutateScope(Guid u, Guid p) => throw new NotSupportedException();
    }

    private const string CreateRoute = "/api/v1/tenants/{tenantId}/automation-rules";
    private const string DeleteRoute = "/api/v1/tenants/{tenantId}/automation-rules/{ruleId}";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace AuditRuntimeHarness;

        [ApiController("tenants/{tenantId}")]
        public sealed class Controller
        {
            [Post("automation-rules")]
            [RequirePermission("automation.manage_tenant")]
            [AuditPermissionDenial("automation_rule", "create")]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("handler-ran"));

            [Delete("automation-rules/{ruleId}")]
            [RequirePermission("automation.manage_tenant")]
            [AuditPermissionDenial("automation_rule", "delete", EntityIdRouteParameter = "ruleId")]
            public Task<IResult> Delete([CurrentUser] Guid userId, Guid tenantId, Guid ruleId) =>
                Task.FromResult(Results.Text("handler-ran"));
        }
        """;
}
