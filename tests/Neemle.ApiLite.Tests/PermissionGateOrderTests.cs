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
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly Guid OwningTenantId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string TenantKey = "harness.tenant";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace GateOrderHarness;

        [ApiController("workspaces/{workspaceId}")]
        public class HarnessTenantPermissionController
        {
            [Get("things")]
            [RequirePermission("harness.tenant")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid workspaceId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }

        [ApiController("projects/{projectId}")]
        public class HarnessProjectPermissionController
        {
            [Get("things")]
            [RequirePermission("harness.tenant")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid projectId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("GateOrderHarness", HarnessSource));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Theory]
    [InlineData("/api/v1/workspaces/{workspaceId}/things")]
    [InlineData("/api/v1/projects/{projectId}/things")]
    public async Task Tenant_hook_denial_short_circuits_before_the_permission_gate_is_consulted(string route)
    {
        var authorizer = new RecordingAuthorizer(granted: true);

        var actual = await InvokeAsync(route, authorizer, accessGranted: false);

        Assert.Equal(403, actual.StatusCode);
        Assert.Empty(authorizer.Calls);
    }

    [Theory]
    [InlineData("/api/v1/workspaces/{workspaceId}/things")]
    [InlineData("/api/v1/projects/{projectId}/things")]
    public async Task Permission_gate_is_reached_exactly_once_when_the_tenant_hook_grants(string route)
    {
        var authorizer = new RecordingAuthorizer(granted: false);

        var actual = await InvokeAsync(route, authorizer, accessGranted: true);

        Assert.Equal(403, actual.StatusCode);
        Assert.Single(authorizer.Calls);
    }

    [Fact]
    public async Task Tenant_route_reaches_the_gate_with_the_hook_resolved_tenant()
    {
        var authorizer = new RecordingAuthorizer(granted: true);

        var actual = await InvokeAsync("/api/v1/workspaces/{workspaceId}/things", authorizer, accessGranted: true);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal("handler-ran", actual.Text);
        Assert.Equal([(Uid.ToString(), TenantKey, (Guid?)TenantId)], authorizer.Calls);
    }

    [Fact]
    public async Task Project_only_route_reaches_the_gate_with_the_tenant_resolved_from_the_project()
    {
        var authorizer = new RecordingAuthorizer(granted: true);

        var actual = await InvokeAsync("/api/v1/projects/{projectId}/things", authorizer, accessGranted: true);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal([(Uid.ToString(), TenantKey, (Guid?)OwningTenantId)], authorizer.Calls);
        Assert.NotEqual(TenantId, OwningTenantId);
    }

    [Fact]
    public async Task Permission_denial_emits_the_shared_Forbidden_body_and_no_other_side_effect()
    {
        var authorizer = new RecordingAuthorizer(granted: false);
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), Services(new RecordingAuthorizer(true), accessGranted: true));

        var actual = await InvokeAsync("/api/v1/workspaces/{workspaceId}/things", authorizer, accessGranted: true);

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
        var built = Build("GateOrderHarness", HarnessSource);

        AssertNoErrors("generator", built.GeneratorDiagnostics);
        AssertNoErrors("emit", built.EmitDiagnostics);
        Assert.NotNull(built.Bytes);
    }

    [Fact]
    public void Emitted_gate_reads_the_tenant_from_RequestFacts_and_never_from_RouteValues()
    {
        var generated = Generated.Value.Source;

        Assert.Contains(
            $"HasPermissionAsync(__uid, \"{TenantKey}\", global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId)",
            generated);
        Assert.DoesNotContain("HasPermissionAsync(__uid, \"" + TenantKey + "\", global::System.Guid.Parse(ctx.Request.RouteValues", generated);

        var deposit = generated.IndexOf("RequestFacts.Of(ctx).TenantId = __wsId", StringComparison.Ordinal);
        var gate = generated.IndexOf("HasPermissionAsync(__uid,", StringComparison.Ordinal);
        Assert.True(deposit >= 0, "the tenant hook's deposit is missing from the emitted source");
        Assert.True(gate > deposit, "the permission gate must be emitted AFTER the hook that deposits the tenant it reads");
    }

    private static async Task<Captured> InvokeAsync(string route, RecordingAuthorizer authorizer, bool accessGranted)
    {
        var sp = Services(authorizer, accessGranted);
        var endpoint = EndpointFor(Loaded.Value, route, sp, expectedCount: 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>
        {
            ["projectId"] = ProjectId.ToString(),
            ["workspaceId"] = TenantId.ToString(),
        });
    }

    private static IServiceProvider Services(RecordingAuthorizer authorizer, bool accessGranted)
    {
        var services = BaseServices(Uid.ToString());
        services.AddSingleton<IAuthorizer>(authorizer);
        services.AddSingleton<ITenantAccess>(new StubAccess(accessGranted));
        return services.BuildServiceProvider();
    }

    private sealed class StubAccess(bool granted) : ITenantAccess
    {
        public Task<bool> CanAccessProject(Guid userId, Guid projectId) => Task.FromResult(granted);
        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => Task.FromResult(granted);
        public Task<Guid?> ProjectTenantId(Guid projectId) => Task.FromResult<Guid?>(OwningTenantId);

        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
        public Task<bool> CanMutateProject(Guid userId, Guid projectId) => throw new NotSupportedException(nameof(CanMutateProject));
    }
}
