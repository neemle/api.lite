using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, authorization escalation (privilege): a [RequirePermission] action is denied (403) to a caller the
// host's authorizer refuses, is asked about the right user, permission and tenant, and the denial can be audited.
[Trait("Layer", "Integration")]
public sealed class SecPermissionGateTests
{
    private static readonly Guid Actor = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid DocId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    private const string Delete = "/api/v1/tenants/{tenantId}/docs/{id}";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace SecPermission;

        public static class Marker
        {
            public static int Calls;

            public static Task<IResult> Ran(string what)
            {
                Calls++;
                return Task.FromResult(Results.Text("ran:" + what, "text/plain"));
            }
        }

        [ApiController("tenants/{tenantId}/docs")]
        public class DocsController
        {
            [Delete("{id}")] [RequirePermission("docs.delete")]
            [AuditPermissionDenial("document", "delete", EntityIdRouteParameter = "id")]
            public Task<IResult> Remove([CurrentUser] Guid userId, Guid tenantId, Guid id) => Marker.Ran("delete");

            [Put("{id}")] [RequirePermission("docs.write")]
            public Task<IResult> Replace([CurrentUser] Guid userId, Guid tenantId, Guid id) => Marker.Ran("write");
        }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() =>
        Build("SecPermission", Source, declarations: TenantDeclarations.Access + TenantDeclarations.DenialAudit)
            .Load());

    [Fact(DisplayName = "[SEC][UC-006] a caller the authorizer refuses gets 403 and the action is not called, and the "
                        + "authorizer is asked once about THAT user and THAT permission, "
                        + "after the access question of THAT tenant")]
    public async Task A_denied_permission_answers_403_and_the_authorizer_is_asked_precisely()
    {
        var run = new Run(granted: false);

        var response = await run.Send("DELETE", Delete, TenantA);

        Assert.Equal(403, response.Status);
        Assert.Equal("{\"error\":\"Forbidden\"}", response.Text);
        Assert.Equal([(Actor.ToString(), "docs.delete")], run.Authorizer.Calls);
        Assert.Equal(["CanAccessTenant:" + TenantA], run.Access.Calls);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-006] a caller the authorizer grants runs the action, so the 403 is the permission "
                        + "check and not a harness that refuses")]
    public async Task A_granted_permission_runs_the_action()
    {
        var run = new Run(granted: true);

        var response = await run.Send("DELETE", Delete, TenantA);

        Assert.Equal("ran:delete", response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Empty(run.Audit.Rows);
    }

    [Fact(DisplayName = "[SEC][UC-006] a tenant the actor cannot reach is denied BEFORE the authorizer is asked: the "
                        + "permission check is no oracle for another tenant's rights, and nothing is audited")]
    public async Task A_tenant_denial_never_consults_the_authorizer()
    {
        var run = new Run(granted: true);

        var response = await run.Send("DELETE", Delete, TenantB);

        Assert.Equal(403, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
        Assert.Empty(run.Authorizer.Calls);
        Assert.Empty(run.Audit.Rows);
    }

    [Fact(DisplayName = "[SEC][UC-006] a denial of an action that declares [AuditPermissionDenial] records ONE row "
                        + "naming the actor, the tenant, the entity and the id from the route, and an action that "
                        + "declares none records nothing")]
    public async Task A_denial_is_audited_once_with_the_route_entity_id()
    {
        var run = new Run(granted: false);

        var audited = await run.Send("DELETE", Delete, TenantA);
        var silent = await run.Send("PUT", Delete, TenantA);

        Assert.Equal(403, audited.Status);
        Assert.Equal(403, silent.Status);
        Assert.Equal((0, 0), (audited.Ran, silent.Ran));
        var row = Assert.Single(run.Audit.Rows);
        Assert.Equal(new PermissionDenialAudit(Actor, TenantA, null, "document", DocId, "delete"), row);
    }

    [Fact(DisplayName = "[SEC][UC-004] an unauthenticated request to a permission action is answered 401 and neither "
                        + "the authorizer is asked nor a denial recorded")]
    public async Task An_unauthenticated_request_records_no_denial()
    {
        var run = new Run(granted: false, user: null);

        var response = await run.Send("DELETE", Delete, TenantA);

        Assert.Equal(401, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
        Assert.Empty(run.Authorizer.Calls);
        Assert.Empty(run.Audit.Rows);
    }

    [Fact(DisplayName = "[SEC][UC-004] when the admission stage denies, the authorizer is not asked and the action is "
                        + "not run: admission comes before the permission check")]
    public async Task A_denying_admission_stage_stops_before_the_permission_check()
    {
        var run = new Run(granted: true, admits: false);

        var response = await run.Send("DELETE", Delete, TenantA);

        Assert.Equal(1, run.Admission.Asked);
        Assert.Empty(run.Authorizer.Calls);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    private sealed class Run
    {
        public Run(bool granted, string? user = "11111111-1111-1111-1111-111111111111", bool admits = true)
        {
            Authorizer = new RecordingAuthorizer(granted);
            Admission = new SecCountingAdmission(admits);
            Access.Access.Add((Actor, TenantA));
            var services = BaseServices(user);
            services.AddSingleton<IAuthorizer>(Authorizer);
            services.AddSingleton<ITenantAccess>(Access);
            services.AddSingleton<IPermissionDenialAudit>(Audit);
            services.AddSingleton<IAdmissionStage>(Admission);
            Provider = services.BuildServiceProvider();
        }

        public RecordingAuthorizer Authorizer { get; }

        public SecAccess Access { get; } = new();

        public SecCountingAdmission Admission { get; }

        public SecRecordingAudit Audit { get; } = new();

        private IServiceProvider Provider { get; }

        public Task<SecEndpoints.Response> Send(string verb, string route, Guid tenant) =>
            SecEndpoints.SendAsync(
                Loaded.Value, Provider, verb, route,
                new Dictionary<string, string> { ["tenantId"] = tenant.ToString(), ["id"] = DocId.ToString() });
    }
}
