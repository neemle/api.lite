using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class TenantResolutionHookTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid OwningTenantId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string StageHead =
        "if (!(await ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.IAccountStage>().AdmitAsync(ctx)))";

    public enum TokenShape { Tenant, Project, Neither }

    private const string DepositHarness = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace TenantDepositHarness;

        [ApiController("workspaces/{workspaceId}/open")]
        public class TenantOpenController
        {
            [Get("")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid workspaceId) =>
                Task.FromResult(Results.Text("ran", "text/plain"));
        }

        [ApiController("projects/{projectId}/open")]
        public class ProjectOpenController
        {
            [Get("")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid projectId) =>
                Task.FromResult(Results.Text("ran", "text/plain"));
        }

        [ApiController("plain/open")]
        public class PlainOpenController
        {
            [Get("")]
            public Task<IResult> List([CurrentUser] Guid userId) =>
                Task.FromResult(Results.Text("ran", "text/plain"));
        }
        """;

    private static readonly Lazy<Assembly> Deposits = new(() => Build("TenantDepositHarness", DepositHarness).Load());

    private static string RouteOf(TokenShape shape) => shape switch
    {
        TokenShape.Tenant => "/api/v1/workspaces/{workspaceId}/open",
        TokenShape.Project => "/api/v1/projects/{projectId}/open",
        _ => "/api/v1/plain/open",
    };

    private sealed record Deposit(int StatusCode, Guid? TenantId, Guid? ProjectId, List<string> Calls);

    private static async Task<Deposit> InvokeAsync(TokenShape shape, bool accessGranted, bool projectResolvesToTenant = true)
    {
        var access = new RecordingAccess(accessGranted, projectResolvesToTenant ? OwningTenantId : null);
        var services = BaseServices(Uid.ToString());
        services.AddSingleton<IAuthorizer>(new StubAuthorizer(true));
        services.AddSingleton<ITenantAccess>(access);
        var sp = services.BuildServiceProvider();

        var endpoint = EndpointFor(Deposits.Value, RouteOf(shape), sp, expectedCount: 3);
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.RouteValues["workspaceId"] = TenantId.ToString();
        ctx.Request.RouteValues["projectId"] = ProjectId.ToString();
        ctx.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(ctx);
        return new Deposit(ctx.Response.StatusCode, RequestFacts.Of(ctx).TenantId, RequestFacts.Of(ctx).ProjectId, access.Calls);
    }

    [Theory]
    [InlineData(TokenShape.Tenant)]
    [InlineData(TokenShape.Project)]
    public async Task Inaccessible_tenant_or_project_is_forbidden_before_the_handler_runs(TokenShape shape)
    {
        var run = await InvokeAsync(shape, accessGranted: false);

        Assert.Equal(403, run.StatusCode);
        Assert.Null(run.TenantId);
        Assert.Null(run.ProjectId);
    }

    [Fact]
    public async Task Accessible_tenant_deposits_only_TenantId()
    {
        var run = await InvokeAsync(TokenShape.Tenant, accessGranted: true);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(TenantId, run.TenantId);
        Assert.Null(run.ProjectId);
        Assert.Equal(["CanAccessTenant"], run.Calls);
    }

    [Fact]
    public async Task Accessible_project_deposits_ProjectId_and_its_resolved_owning_TenantId()
    {
        var run = await InvokeAsync(TokenShape.Project, accessGranted: true);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(ProjectId, run.ProjectId);
        Assert.Equal(OwningTenantId, run.TenantId);
        Assert.NotEqual(TenantId, run.TenantId);
        Assert.Equal(["CanAccessProject", "ProjectTenantId"], run.Calls);
    }

    [Fact]
    public async Task Project_branch_still_deposits_ProjectId_when_the_tenant_resolution_comes_back_null()
    {
        var run = await InvokeAsync(TokenShape.Project, accessGranted: true, projectResolvesToTenant: false);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(ProjectId, run.ProjectId);
        Assert.Null(run.TenantId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Route_with_neither_token_has_no_gate_and_deposits_nothing(bool accessGranted)
    {
        var run = await InvokeAsync(TokenShape.Neither, accessGranted);

        Assert.Equal(200, run.StatusCode);
        Assert.Null(run.TenantId);
        Assert.Null(run.ProjectId);
        Assert.Empty(run.Calls);
    }

    [Theory]
    [InlineData("workspaces/{workspaceId}/things", "workspaceId")]
    [InlineData("projects/{projectId}/things", "projectId")]
    public void Emitted_endpoint_wires_the_post_auth_tenant_resolution_hook_in_order(string route, string token)
    {
        var src = ActionText(route);

        var authIdx = src.IndexOf("IAuthenticator>().Authenticate(ctx)", StringComparison.Ordinal);
        var permissionIdx = src.IndexOf(".HasPermissionAsync(__uid, \"fixture.read\"", StringComparison.Ordinal);
        var hookIdx = src.IndexOf("RouteValues[\"" + token + "\"]", StringComparison.Ordinal);
        var ctorIdx = src.IndexOf("var __c = new ", StringComparison.Ordinal);

        Assert.True(authIdx >= 0, "Authenticate call not found");
        Assert.True(hookIdx > authIdx, token + " hook must come after Authenticate");
        Assert.True(permissionIdx > hookIdx, "permission gate must come after the tenant hook — it is tenant-scoped and evaluates the tenant it resolves");
        Assert.True(ctorIdx > permissionIdx, "controller construction / handler binding must come after the permission gate");

        var hookBlock = src[hookIdx..permissionIdx];
        if (token == "workspaceId")
        {
            Assert.Contains("var __wsAccess = ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.ITenantAccess>();", hookBlock);
            Assert.Contains("if (!(await __wsAccess.CanAccessTenant(global::System.Guid.Parse(__uid), __wsId)))", hookBlock);
            Assert.Contains("global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId", hookBlock);
        }
        else
        {
            Assert.Contains(".CanAccessProject(", hookBlock);
            Assert.Contains(".ProjectTenantId(", hookBlock);
            Assert.Contains("global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId", hookBlock);
            Assert.Contains("global::Neemle.ApiLite.RequestFacts.Of(ctx).ProjectId", hookBlock);
        }
        Assert.DoesNotContain("catch (global::System.FormatException", hookBlock);
        Assert.Contains("global::Neemle.ApiLite.ApiHelpers.Forbidden()", hookBlock);
        Assert.DoesNotContain("StatusCode(403)", hookBlock);

        var permissionBlock = src[permissionIdx..ctorIdx];
        Assert.Contains("global::Neemle.ApiLite.ApiHelpers.Forbidden()", permissionBlock);
        Assert.DoesNotContain("StatusCode(403)", permissionBlock);

        Assert.Contains("HasPermissionAsync(__uid, \"fixture.read\", global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId)", permissionBlock);
        var permissionCode = string.Join(
            "\n", permissionBlock.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        Assert.DoesNotContain("RouteValues", permissionCode);
    }

    [Theory(DisplayName = "the emitted endpoint emits the account stage once, after the last tenant hook statement, before the "
                        + "permission gate and before the controller construction")]
    [InlineData("workspaces/{workspaceId}/things", "RequestFacts.Of(ctx).TenantId = __wsId")]
    [InlineData("projects/{projectId}/things", "RequestFacts.Of(ctx).TenantId = __pjWsV")]
    public void Emitted_endpoint_emits_the_account_stage_once_between_the_hooks_and_the_permission_gate(string route, string lastHook)
    {
        var src = ActionText(route);

        var stageIdx = src.IndexOf(StageHead, StringComparison.Ordinal);
        var lastHookIdx = src.IndexOf(lastHook, StringComparison.Ordinal);
        var permissionIdx = src.IndexOf(".HasPermissionAsync(__uid, \"fixture.read\"", StringComparison.Ordinal);
        var ctorIdx = src.IndexOf("var __c = new ", StringComparison.Ordinal);

        Assert.True(stageIdx >= 0, "the account stage statement was not found");
        Assert.Equal(stageIdx, src.LastIndexOf(StageHead, StringComparison.Ordinal));
        Assert.Equal(1, src.Split("IAccountStage", StringSplitOptions.None).Length - 1);
        Assert.True(lastHookIdx >= 0, "the last tenant hook statement was not found");
        Assert.True(stageIdx > lastHookIdx, "the stage must come after the last tenant hook statement");
        Assert.True(permissionIdx > stageIdx, "the stage must come before the permission gate");
        Assert.True(ctorIdx > permissionIdx, "controller construction must come after the permission gate");
    }

    private const string HookHarness = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace TenantHookHarness;

        [ApiController("workspaces/{workspaceId}/things")]
        public class TenantHookController
        {
            [Get("")]
            [RequirePermission("fixture.read")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid workspaceId) =>
                Task.FromResult(Results.Text("listed", "text/plain"));
        }

        [ApiController("projects/{projectId}/things")]
        public class ProjectHookController
        {
            [Get("")]
            [RequirePermission("fixture.read")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid projectId) =>
                Task.FromResult(Results.Text("listed", "text/plain"));
        }
        """;

    private static readonly Lazy<string> HookEndpoint = new(() =>
    {
        var built = Build("TenantHookHarness", HookHarness);
        AssertNoErrors("generator", built.GeneratorDiagnostics);
        Assert.False(string.IsNullOrWhiteSpace(built.Source), "the endpoint generator emitted nothing");
        return built.Source;
    });

    private static string ActionText(string route)
    {
        var all = HookEndpoint.Value;
        var start = all.IndexOf(route + "\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no emitted action for route " + route);
        var next = all.IndexOf("app.Map", start, StringComparison.Ordinal);
        return next < 0 ? all[start..] : all[start..next];
    }

    private sealed class RecordingAccess(bool granted, Guid? owningTenant) : ITenantAccess
    {
        public List<string> Calls { get; } = [];

        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId)
        {
            Calls.Add(nameof(CanAccessTenant));
            return Task.FromResult(granted);
        }

        public Task<bool> CanAccessProject(Guid userId, Guid projectId)
        {
            Calls.Add(nameof(CanAccessProject));
            return Task.FromResult(granted);
        }

        public Task<Guid?> ProjectTenantId(Guid projectId)
        {
            Calls.Add(nameof(ProjectTenantId));
            return Task.FromResult(owningTenant);
        }

        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
        public Task<bool> CanMutateProject(Guid userId, Guid projectId) => throw new NotSupportedException(nameof(CanMutateProject));
    }
}
