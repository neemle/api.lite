using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class PermissionGateOrderTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ScopeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly Guid OwningTenantId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string TenantKey = "harness.tenant";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace GateOrderHarness;

        [ApiController("tenants/{tenantId}")]
        public class HarnessTenantPermissionController
        {
            [Get("things")]
            [RequirePermission("harness.tenant")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }

        [ApiController("scopes/{scopeId}")]
        public class HarnessScopePermissionController
        {
            [Get("things")]
            [RequirePermission("harness.tenant")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated = new(() =>
        Build("GateOrderHarness", HarnessSource, declarations: TenantDeclarations.Access));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Theory]
    [InlineData("/api/v1/tenants/{tenantId}/things")]
    [InlineData("/api/v1/scopes/{scopeId}/things")]
    public async Task Tenant_hook_denial_short_circuits_before_the_permission_gate_is_consulted(string route)
    {
        var authorizer = new RecordingAuthorizer(granted: true);

        var actual = await InvokeAsync(route, authorizer, accessGranted: false);

        Assert.Equal(403, actual.StatusCode);
        Assert.Empty(authorizer.Calls);
    }

    [Theory]
    [InlineData("/api/v1/tenants/{tenantId}/things")]
    [InlineData("/api/v1/scopes/{scopeId}/things")]
    public async Task Permission_gate_is_reached_exactly_once_when_the_tenant_hook_grants(string route)
    {
        var authorizer = new RecordingAuthorizer(granted: false);

        var actual = await InvokeAsync(route, authorizer, accessGranted: true);

        Assert.Equal(403, actual.StatusCode);
        Assert.Single(authorizer.Calls);
    }

    [Fact]
    public async Task Tenant_route_reaches_the_gate_after_the_hook_asked_about_the_route_tenant()
    {
        var authorizer = new RecordingAuthorizer(granted: true);
        var asked = new List<string>();

        var actual = await InvokeAsync("/api/v1/tenants/{tenantId}/things", authorizer, accessGranted: true, asked);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal("handler-ran", actual.Text);
        Assert.Equal([(Uid.ToString(), TenantKey)], authorizer.Calls);
        Assert.Equal([$"CanAccessTenant:{TenantId}"], asked);
    }

    [Fact]
    public async Task Scope_only_route_reaches_the_gate_after_the_hook_resolved_the_tenant_of_the_scope()
    {
        var authorizer = new RecordingAuthorizer(granted: true);
        var asked = new List<string>();

        var actual = await InvokeAsync("/api/v1/scopes/{scopeId}/things", authorizer, accessGranted: true, asked);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal([(Uid.ToString(), TenantKey)], authorizer.Calls);
        Assert.Equal([$"CanAccessScope:{ScopeId}", $"ScopeTenantId:{ScopeId}"], asked);
    }

    [Fact]
    public async Task Permission_denial_emits_the_shared_Forbidden_body_and_no_other_side_effect()
    {
        var authorizer = new RecordingAuthorizer(granted: false);
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), Services(new RecordingAuthorizer(true), accessGranted: true));

        var actual = await InvokeAsync("/api/v1/tenants/{tenantId}/things", authorizer, accessGranted: true);

        Assert.Equal(403, actual.StatusCode);
        Assert.Equal(expected.StatusCode, actual.StatusCode);
        Assert.Equal(expected.Body, actual.Body);
        Assert.Equal(expected.ContentType, actual.ContentType);
        Assert.Equal("{\"error\":\"Forbidden\"}", actual.Text);
        Assert.DoesNotContain("handler-ran", actual.Text);
    }

    [Fact]
    public void Generator_emits_the_endpoint_assembly_with_no_errors()
    {
        var built = Build("GateOrderHarness", HarnessSource, declarations: TenantDeclarations.Access);

        AssertNoErrors("generator", built.GeneratorDiagnostics);
        AssertNoErrors("emit", built.EmitDiagnostics);
        Assert.NotNull(built.Bytes);
    }

    [Fact]
    public void Emitted_gate_follows_the_tenant_deposit_and_never_reads_RouteValues()
    {
        var generated = Generated.Value.Source;

        Assert.Contains($"HasPermissionAsync(__uid, \"{TenantKey}\")", generated);
        Assert.DoesNotContain("HasPermissionAsync(__uid, \"" + TenantKey + "\", global::System.Guid.Parse(ctx.Request.RouteValues", generated);

        var deposit = generated.IndexOf("RequestFacts.Of(ctx).TenantId = __tenantId", StringComparison.Ordinal);
        var gate = generated.IndexOf("HasPermissionAsync(__uid,", StringComparison.Ordinal);
        Assert.True(deposit >= 0, "the tenant hook's deposit is missing from the emitted source");
        Assert.True(gate > deposit, "the permission gate must be emitted AFTER the hook that deposits the tenant");
    }

    private static async Task<Captured> InvokeAsync(
        string route, RecordingAuthorizer authorizer, bool accessGranted, List<string>? asked = null)
    {
        var sp = Services(authorizer, accessGranted, asked);
        var endpoint = EndpointFor(Loaded.Value, route, sp, expectedCount: 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>
        {
            ["scopeId"] = ScopeId.ToString(),
            ["tenantId"] = TenantId.ToString(),
        });
    }

    private static IServiceProvider Services(
        RecordingAuthorizer authorizer, bool accessGranted, List<string>? asked = null)
    {
        var services = BaseServices(Uid.ToString());
        services.AddSingleton<IAuthorizer>(authorizer);
        services.AddSingleton<ITenantAccess>(new StubAccess(accessGranted, asked ?? []));
        return services.BuildServiceProvider();
    }

    private sealed class StubAccess(bool granted, List<string> asked) : ITenantAccess
    {
        private Task<T> Asked<T>(string question, T answer)
        {
            asked.Add(question);
            return Task.FromResult(answer);
        }

        public Task<bool> CanAccessScope(Guid userId, Guid scopeId) => Asked($"CanAccessScope:{scopeId}", granted);
        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => Asked($"CanAccessTenant:{tenantId}", granted);
        public Task<Guid?> ScopeTenantId(Guid scopeId) => Asked<Guid?>($"ScopeTenantId:{scopeId}", OwningTenantId);

        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
        public Task<bool> CanMutateScope(Guid userId, Guid scopeId) => throw new NotSupportedException(nameof(CanMutateScope));
    }
}
