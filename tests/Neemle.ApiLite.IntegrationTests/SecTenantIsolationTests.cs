using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, authorization escalation (IDOR) and cross-tenant isolation (§202.9): the library stores no tenant
// rows, so its tenant surface is the route gate. An actor of tenant A is denied tenant B on every verb a route can
// carry; a route with no tenant token is the shared case and is not gated.
[Trait("Layer", "Integration")]
public sealed class SecTenantIsolationTests
{
    private static readonly Guid Actor = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Stranger = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ScopeA = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid RowId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    private const string Things = "/api/v1/tenants/{tenantId}/things";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace SecTenant;

        public static class Marker
        {
            public static int Calls;

            public static Task<IResult> Ran(string what)
            {
                Calls++;
                return Task.FromResult(Results.Text("ran:" + what, "text/plain"));
            }
        }

        [ApiController("tenants/{tenantId}/things")]
        public class ThingsController
        {
            [Get("")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) => Marker.Ran("read:" + tenantId);

            [Post("")]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => Marker.Ran("create:" + tenantId);

            [Put("{id}")]
            public Task<IResult> Replace([CurrentUser] Guid userId, Guid tenantId, Guid id) =>
                Marker.Ran("update:" + tenantId);

            [Delete("{id}")]
            public Task<IResult> Remove([CurrentUser] Guid userId, Guid tenantId, Guid id) =>
                Marker.Ran("delete:" + tenantId);

            [Post("owner")] [RequireTenantOwner]
            public Task<IResult> OwnerOnly([CurrentUser] Guid userId, Guid tenantId) => Marker.Ran("owner:" + tenantId);

            [Post("member")] [RequireTenantMember]
            public Task<IResult> MemberOnly([CurrentUser] Guid userId, Guid tenantId) =>
                Marker.Ran("member:" + tenantId);
        }

        [ApiController("scopes/{scopeId}/items")]
        public class ItemsController
        {
            [Get("")]
            public Task<IResult> Read([CurrentUser] Guid userId, Guid scopeId) => Marker.Ran("scope-read:" + scopeId);

            [Put("{id}")] [RequireScopeMutate]
            public Task<IResult> Write([CurrentUser] Guid userId, Guid scopeId, Guid id) =>
                Marker.Ran("scope-write:" + scopeId);
        }

        [ApiController("catalog")]
        public class CatalogController
        {
            [Get("")]
            public Task<IResult> List([CurrentUser] Guid userId) => Marker.Ran("catalog");
        }
        """;

    private static readonly Lazy<Assembly> Loaded =
        new(() => Build("SecTenant", Source, declarations: TenantDeclarations.Owning).Load());

    public static TheoryData<string, string, string> Verbs => new()
    {
        { "GET", Things, "read" },
        { "POST", Things, "create" },
        { "PUT", Things + "/{id}", "update" },
        { "DELETE", Things + "/{id}", "delete" },
    };

    [Theory(DisplayName = "[SEC][UC-005] an actor of tenant A is DENIED tenant B's route on read, create, update and "
                          + "delete: 403, the action never runs and no tenant fact is deposited")]
    [MemberData(nameof(Verbs))]
    public async Task An_actor_of_tenant_A_is_denied_tenant_B_on_every_verb(string verb, string route, string marker)
    {
        var access = Tenants();

        var response = await Send(access, verb, route, TenantB);

        Assert.Equal(403, response.Status);
        Assert.Equal("{\"error\":\"Forbidden\"}", response.Text);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
        Assert.Null(response.Facts.TenantId);
        Assert.Equal(["CanAccessTenant:" + TenantB], access.Calls);
        Assert.NotEmpty(marker);
    }

    [Theory(DisplayName = "[SEC][UC-005] the same actor on its OWN tenant runs every verb and the gate deposits that "
                          + "tenant, so the denial above is the tenant check and not a harness that refuses")]
    [MemberData(nameof(Verbs))]
    public async Task The_actor_reaches_its_own_tenant_on_every_verb(string verb, string route, string marker)
    {
        var response = await Send(Tenants(), verb, route, TenantA);

        Assert.Equal(200, response.Status);
        Assert.Equal("ran:" + marker + ":" + TenantA, response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Equal(TenantA, response.Facts.TenantId);
    }

    [Fact(DisplayName = "[SEC][UC-005] the tenant a Guid parameter binds is the one the gate checked from the route, "
                        + "never a tenantId the caller adds to the query string or a header")]
    public async Task The_tenant_cannot_be_swapped_after_the_gate()
    {
        var access = Tenants();

        var response = await Send(access, "GET", Things, TenantA, ctx =>
        {
            ctx.Request.QueryString = new QueryString("?tenantId=" + TenantB + "&TenantId=" + TenantB);
            ctx.Request.Headers["X-Tenant-Id"] = TenantB.ToString();
        });

        Assert.Equal("ran:read:" + TenantA, response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Equal(["CanAccessTenant:" + TenantA], access.Calls);
        Assert.Equal(TenantA, response.Facts.TenantId);
    }

    [Theory(DisplayName = "[SEC][UC-005] a tenant token that is not a Guid never reaches the tenant check or the "
                          + "action: parsing fails first and the request is answered 400 (APIL-131 D7)")]
    [InlineData("not-a-guid")]
    [InlineData("../../etc/passwd")]
    [InlineData("' OR 1=1 --")]
    [InlineData("")]
    public async Task A_malformed_tenant_token_never_reaches_the_gate_or_the_action(string token)
    {
        var access = Tenants();

        var response = await SecEndpoints.SendAsync(
            Loaded.Value, Services(access, Actor.ToString()), "GET", Things,
            new Dictionary<string, string> { ["tenantId"] = token });

        Assert.Equal(400, response.Status);
        Assert.Equal("{\"error\":\"route parameter 'tenantId' must be a valid guid\"}", response.Text);
        Assert.Empty(access.Calls);
        Assert.Equal(0, SecProbe.Calls(Loaded.Value));
    }

    [Theory(DisplayName = "[SEC][UC-005] [RequireTenantOwner] and [RequireTenantMember] REPLACE the default check: a "
                          + "caller who can reach the tenant but is not its owner (or member) is denied")]
    [InlineData("/owner", "TenantOwner:")]
    [InlineData("/member", "IsTenantMember:")]
    public async Task The_owner_and_member_predicates_deny_a_caller_who_only_reaches(string tail, string call)
    {
        var access = Tenants();
        access.Owners[TenantA] = Stranger;

        var response = await Send(access, "POST", Things + tail, TenantA);

        Assert.Equal(403, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
        Assert.Equal([call + TenantA], access.Calls);
        Assert.Null(response.Facts.TenantId);
    }

    [Theory(DisplayName = "[SEC][UC-005] the same predicates admit the owner and a member, so their denial is the "
                          + "predicate alone")]
    [InlineData("/owner", "owner")]
    [InlineData("/member", "member")]
    public async Task The_owner_and_member_predicates_admit_who_they_name(string tail, string marker)
    {
        var access = Tenants();
        access.Owners[TenantA] = Actor;
        access.Members.Add((Actor, TenantA));

        var response = await Send(access, "POST", Things + tail, TenantA);

        Assert.Equal("ran:" + marker + ":" + TenantA, response.Text);
        Assert.Equal(1, response.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-005] a scope the actor cannot read is denied (403, no scope fact), and a reader who "
                        + "cannot mutate is denied on a [RequireScopeMutate] route")]
    public async Task A_scope_gate_denies_a_non_reader_and_a_non_writer()
    {
        var stranger = Tenants();
        var reader = Tenants();
        reader.ScopeReaders.Add((Actor, ScopeA));

        var unreadable = await SendScope(stranger, "GET", "/api/v1/scopes/{scopeId}/items");
        var unwritable = await SendScope(reader, "PUT", "/api/v1/scopes/{scopeId}/items/{id}");

        Assert.Equal((0, 0), (unreadable.Ran, unwritable.Ran));
        Assert.Equal(403, unreadable.Status);
        Assert.Null(unreadable.Facts.ScopeId);
        Assert.Equal(403, unwritable.Status);
        Assert.Null(unwritable.Facts.ScopeId);
        Assert.Equal(["CanMutateScope:" + ScopeA], reader.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-005] a scope reader and writer is admitted and the gate deposits the scope and the "
                        + "tenant that owns it")]
    public async Task A_scope_gate_admits_a_writer_and_deposits_the_owning_tenant()
    {
        var access = Tenants();
        access.ScopeReaders.Add((Actor, ScopeA));
        access.ScopeWriters.Add((Actor, ScopeA));
        access.ScopeTenants[ScopeA] = TenantA;

        var response = await SendScope(access, "PUT", "/api/v1/scopes/{scopeId}/items/{id}");

        Assert.Equal("ran:scope-write:" + ScopeA, response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Equal((ScopeA, TenantA), (response.Facts.ScopeId, response.Facts.TenantId));
    }

    [Fact(DisplayName = "[SEC][UC-005] a route with no tenant token is the shared case: an authenticated actor reaches "
                        + "it and no tenant question is asked")]
    public async Task A_route_without_a_tenant_token_is_not_gated()
    {
        var access = Tenants();

        var response = await SecEndpoints.SendAsync(
            Loaded.Value, Services(access, Actor.ToString()), "GET", "/api/v1/catalog");

        Assert.Equal("ran:catalog", response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Empty(access.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-004] an unauthenticated request to a tenant route is answered 401 before any tenant "
                        + "question, so the gate is no oracle for which tenants exist")]
    public async Task An_unauthenticated_request_asks_no_tenant_question()
    {
        var access = Tenants();

        var response = await SecEndpoints.SendAsync(
            Loaded.Value, Services(access, null), "GET", Things,
            new Dictionary<string, string> { ["tenantId"] = TenantB.ToString() });

        Assert.Equal(401, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
        Assert.Empty(access.Calls);
    }

    [Fact(DisplayName = "[SEC][UC-005] one application serves two callers in turn: each reaches only its own tenant "
                        + "and scope, and nothing of one request (facts, tenant, answer) carries into the next")]
    public async Task One_application_serves_two_callers_without_leaking()
    {
        var access = Tenants();
        access.Access.Add((Stranger, TenantB));
        access.ScopeReaders.Add((Actor, ScopeA));
        access.ScopeTenants[ScopeA] = TenantA;
        var services = BaseServices(null);
        services.AddSingleton<IAuthenticator>(new SecHeaderAuthenticator());
        services.AddSingleton<IAuthorizer>(new RecordingAuthorizer(true));
        services.AddSingleton<ITenantAccess>(access);
        var provider = services.BuildServiceProvider();
        var endpoints = SecEndpoints.Map(Loaded.Value, provider);
        (Guid User, Guid Tenant, int Status)[] round =
            [(Actor, TenantA, 200), (Stranger, TenantA, 403), (Stranger, TenantB, 200), (Actor, TenantB, 403)];

        for (var turn = 0; turn < 5; turn++)
        {
            foreach (var (user, tenant, status) in round)
            {
                var response = await AsCaller(provider, endpoints, user, (Things, "tenantId", tenant));

                Assert.Equal(status, response.Status);
                Assert.Equal(status == 200 ? 1 : 0, response.Ran);
                Assert.Equal(status == 200 ? tenant : null, response.Facts.TenantId);
                Assert.Equal(status == 200 ? "ran:read:" + tenant : "{\"error\":\"Forbidden\"}", response.Text);
            }

            var scope = (Route: "/api/v1/scopes/{scopeId}/items", Token: "scopeId", Id: ScopeA);
            var reads = await AsCaller(provider, endpoints, Actor, scope);
            var refused = await AsCaller(provider, endpoints, Stranger, scope);

            Assert.Equal((200, 403), (reads.Status, refused.Status));
            Assert.Equal((ScopeA, (Guid?)null), (reads.Facts.ScopeId, refused.Facts.ScopeId));
            Assert.Equal((1, 0), (reads.Ran, refused.Ran));
            Assert.Equal(("ran:scope-read:" + ScopeA, "{\"error\":\"Forbidden\"}"), (reads.Text, refused.Text));
        }
    }

    private static Task<SecEndpoints.Response> AsCaller(
        IServiceProvider provider, IReadOnlyList<Microsoft.AspNetCore.Routing.RouteEndpoint> endpoints, Guid user,
        (string Route, string Token, Guid Id) target) =>
        SecEndpoints.SendAsync(Loaded.Value, provider, "GET", target.Route, new SecEndpoints.Input(
            new Dictionary<string, string> { [target.Token] = target.Id.ToString() },
            ctx => ctx.Request.Headers[SecHeaderAuthenticator.Header] = user.ToString(), endpoints));

    private static SecAccess Tenants()
    {
        var access = new SecAccess();
        access.Access.Add((Actor, TenantA));
        return access;
    }

    private static IServiceProvider Services(SecAccess access, string? user)
    {
        var services = BaseServices(user);
        services.AddSingleton<IAuthorizer>(new RecordingAuthorizer(true));
        services.AddSingleton<ITenantAccess>(access);
        return services.BuildServiceProvider();
    }

    private static Task<SecEndpoints.Response> Send(
        SecAccess access, string verb, string route, Guid tenant, Action<HttpContext>? prepare = null) =>
        SecEndpoints.SendAsync(
            Loaded.Value, Services(access, Actor.ToString()), verb, route, new SecEndpoints.Input(
                new Dictionary<string, string> { ["tenantId"] = tenant.ToString(), ["id"] = RowId.ToString() },
                prepare));

    private static Task<SecEndpoints.Response> SendScope(SecAccess access, string verb, string route) =>
        SecEndpoints.SendAsync(
            Loaded.Value, Services(access, Actor.ToString()), verb, route,
            new Dictionary<string, string> { ["scopeId"] = ScopeA.ToString(), ["id"] = RowId.ToString() });
}
