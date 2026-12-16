using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ModelHookRuntimeTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Scope = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Owning = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private const string Forbidden = "{\"error\":\"Forbidden\"}";

    private const string Controller = """
        [ApiController]
        public sealed class LvController
        {
            private static Task<IResult> Seen(HttpContext ctx) => Task.FromResult(Results.Text(
                "ran:" + LvFacts.Of(ctx).TenantId + ":" + LvFacts.Of(ctx).ScopeId, "text/plain"));

            [Authorize] [Get("x/{tenantId}")] public Task<IResult> Tenant(Guid tenantId, HttpContext ctx) => Seen(ctx);
            [Authorize] [LvOwner] [Get("o/{tenantId}")] public Task<IResult> Owner(Guid tenantId, HttpContext ctx) => Seen(ctx);
            [Authorize] [LvKeyed("billing")] [Get("k/{tenantId}")]
            public Task<IResult> Keyed(Guid tenantId, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("s/{scopeId}")] public Task<IResult> ScopeOf(Guid scopeId, HttpContext ctx) => Seen(ctx);
            [Authorize] [LvMutate] [Get("m/{scopeId}")] public Task<IResult> Mutate(Guid scopeId, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [AuditPermissionDenial("entity", "read")] [Get("p/{tenantId}")]
            public Task<IResult> Permitted(Guid tenantId, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")]
            [AuditPermissionDenial("entity", "read", EntityIdRouteParameter = "id")] [Get("pe/{tenantId}/{id}")]
            public Task<IResult> Entity(Guid tenantId, Guid id, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [Get("ps/{scopeId}")]
            public Task<IResult> PermittedScope(Guid scopeId, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("plain")] public Task<IResult> Plain(HttpContext ctx) => Seen(ctx);
        }
        """;

    private static readonly Lazy<Assembly> Lv = new(() => Build(
        "ModelRestLv", ModelRestHosts.Usings + ModelRestHosts.LeaseVibe + ModelRestHosts.LeaseVibeTypes + Controller).Load());

    [Fact(DisplayName = "a granted route asks the Reach of its model, stamps the id and runs the action")]
    public async Task A_granted_route_runs()
    {
        var run = new ModelRun(Lv.Value);
        run.Of("LvAccess");

        var answer = await run.Send("x/{tenantId}", ["tenantId", Tenant.ToString()]);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("ran:" + Tenant + ":", answer.Text);
        Assert.Equal(["CanAccessTenant:" + Tenant], run.Calls());
    }

    [Fact(DisplayName = "a refused Reach answers 403 with the shared body, never runs the action and stamps nothing")]
    public async Task A_refused_route_never_runs()
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Granted", false);

        var answer = await run.Send("x/{tenantId}", ["tenantId", Tenant.ToString()]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(Forbidden, answer.Text);
        Assert.Equal(["CanAccessTenant:" + Tenant], run.Calls());
    }

    [Fact(DisplayName = "a route that names no declared token asks nothing")]
    public async Task A_plain_route_asks_nothing()
    {
        var run = new ModelRun(Lv.Value);
        run.Of("LvAccess");

        var answer = await run.Send("plain");

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("ran::", answer.Text);
        Assert.Empty(run.Calls());
    }

    [Theory(DisplayName = "a declared gate is the only question asked: owner-style and member-style host methods "
                          + "and a gate with a string argument, granted and refused")]
    [InlineData("o/{tenantId}", "TenantOwner:", true, 200)]
    [InlineData("o/{tenantId}", "TenantOwner:", false, 403)]
    [InlineData("k/{tenantId}", "TenantKeyed:billing:", true, 200)]
    [InlineData("k/{tenantId}", "TenantKeyed:billing:", false, 403)]
    public async Task A_gate_is_the_question(string route, string call, bool granted, int status)
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Granted", granted);

        var answer = await run.Send(route, ["tenantId", Tenant.ToString()]);

        Assert.Equal(status, answer.StatusCode);
        Assert.Equal([call + Tenant], run.Calls());
    }

    [Fact(DisplayName = "a model with a parent stamps itself and its parent after its own question")]
    public async Task A_parent_is_stamped()
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Owning", Owning);

        var answer = await run.Send("s/{scopeId}", ["scopeId", Scope.ToString()]);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("ran:" + Owning + ":" + Scope, answer.Text);
        Assert.Equal(["CanAccessScope:" + Scope, "ScopeTenantId:" + Scope], run.Calls());
    }

    [Fact(DisplayName = "a model whose ParentOf finds no parent refuses 403 and never runs the action")]
    public async Task A_missing_parent_refuses()
    {
        var run = new ModelRun(Lv.Value);
        run.Of("LvAccess");

        var answer = await run.Send("s/{scopeId}", ["scopeId", Scope.ToString()]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(Forbidden, answer.Text);
        Assert.Equal(["CanAccessScope:" + Scope, "ScopeTenantId:" + Scope], run.Calls());
    }

    [Fact(DisplayName = "a refused question of a child model never reads its parent")]
    public async Task A_refused_child_reads_no_parent()
    {
        var run = new ModelRun(Lv.Value);
        var access = run.Of("LvAccess");
        ModelRun.Set(access, "Granted", false);
        ModelRun.Set(access, "Owning", Owning);

        var answer = await run.Send("m/{scopeId}", ["scopeId", Scope.ToString()]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(["CanMutateScope:" + Scope], run.Calls());
    }

    [Fact(DisplayName = "a permission on a model route is asked of the root model's Permission method with the root id")]
    public async Task The_permission_goes_to_the_root()
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Owning", Owning);

        var tenant = await run.Send("p/{tenantId}", ["tenantId", Tenant.ToString()]);
        var child = await run.Send("ps/{scopeId}", ["scopeId", Scope.ToString()]);

        Assert.Equal(200, tenant.StatusCode);
        Assert.Equal(200, child.StatusCode);
        Assert.Equal(
            [
                "CanAccessTenant:" + Tenant, "TenantPermission:p.read:" + Tenant,
                "CanAccessScope:" + Scope, "ScopeTenantId:" + Scope, "TenantPermission:p.read:" + Owning,
            ],
            run.Calls());
    }

    [Fact(DisplayName = "a refused permission files the denial through the declared audit service, by name, then "
                        + "answers 403")]
    public async Task A_denied_permission_is_audited()
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Permitted", false);
        var audit = run.Of("LvAudit");

        var answer = await run.Send("p/{tenantId}", ["tenantId", Tenant.ToString()]);

        Assert.Equal(403, answer.StatusCode);
        Assert.Equal(Forbidden, answer.Text);
        var rows = (List<string>)audit.GetType().GetProperty("Rows")!.GetValue(audit)!;
        Assert.Equal([$"{Uid}|entity|{Guid.Empty}|read|{Tenant}"], rows);
    }

    [Fact(DisplayName = "[APIL-131 F16] a refused permission files the entity id the route carries")]
    public async Task A_denied_permission_files_the_route_entity_id()
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Permitted", false);
        var audit = run.Of("LvAudit");
        var entity = Guid.Parse("55555555-5555-5555-5555-555555555555");

        var answer = await run.Send("pe/{tenantId}/{id}", ["tenantId", Tenant.ToString(), "id", entity.ToString()]);

        Assert.Equal(403, answer.StatusCode);
        var rows = (List<string>)audit.GetType().GetProperty("Rows")!.GetValue(audit)!;
        Assert.Equal([$"{Uid}|entity|{entity}|read|{Tenant}"], rows);
    }

    [Theory(DisplayName = "[APIL-131 F16] a malformed entity id is answered 400 before any host question and files no "
                          + "audit row, whether the permission would be granted or refused")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_malformed_entity_id_is_refused_before_the_audit(bool permitted)
    {
        var run = new ModelRun(Lv.Value);
        ModelRun.Set(run.Of("LvAccess"), "Permitted", permitted);
        var audit = run.Of("LvAudit");

        var answer = await run.Send("pe/{tenantId}/{id}", ["tenantId", Tenant.ToString(), "id", "not-a-guid"]);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("{\"error\":\"route parameter 'id' must be a valid guid\"}", answer.Text);
        Assert.Empty((List<string>)audit.GetType().GetProperty("Rows")!.GetValue(audit)!);
        Assert.Empty(run.Calls());
    }

    [Fact(DisplayName = "an unauthenticated call is answered 401 before any host question")]
    public async Task Authentication_comes_first()
    {
        var run = new ModelRun(Lv.Value);
        run.Of("LvAccess");

        var answer = await run.Send("x/{tenantId}", ["tenantId", Tenant.ToString()], services =>
            services.AddSingleton<IAuthenticator>(new StubAuthenticator(null)));

        Assert.Equal(401, answer.StatusCode);
        Assert.Equal("{\"error\":\"Unauthorized\"}", answer.Text);
        Assert.Empty(run.Calls());
    }

    [Fact(DisplayName = "an id text that is not a Guid is not asked about: it is answered 400 (APIL-131 D7)")]
    public async Task A_malformed_id_never_reaches_the_host()
    {
        var run = new ModelRun(Lv.Value);
        run.Of("LvAccess");

        var answer = await run.Send("x/{tenantId}", ["tenantId", "not-a-guid"]);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("{\"error\":\"route parameter 'tenantId' must be a valid guid\"}", answer.Text);
        Assert.Empty(run.Calls());
    }
}
