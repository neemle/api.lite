using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class TenantPredicateGateTests
{
    private static readonly Guid Uid = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid OtherUid = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid TenantId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    private const string OwnerRoute = "/api/v1/tenants/{tenantId}/things";
    private const string MemberRoute = "/api/v1/tenants/{tenantId}/things/join";
    private const string DefaultRoute = "/api/v1/tenants/{tenantId}/things/list";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace PredicateHarness;

        [ApiController("tenants/{tenantId}/things")]
        public class HarnessController
        {
            [Post("")]
            [RequireTenantOwner]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("created:" + tenantId, "text/plain"));

            [Post("join")]
            [RequireTenantMember]
            public Task<IResult> Join([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("joined:" + tenantId, "text/plain"));

            [Get("list")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("listed:" + tenantId, "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated =
        new(() => Build("PredicateHarness", HarnessSource, declarations: TenantDeclarations.Owning));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Fact(DisplayName = "[RequireTenantOwner] REPLACES the default predicate — a member who is not the owner is denied")]
    public async Task Owner_gated_route_denies_a_member_who_is_not_the_owner()
    {
        var access = new RecordingAccess(owner: OtherUid, isMember: true, canAccess: true);
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), new ServiceCollection().AddLogging().BuildServiceProvider());

        var run = await InvokeAsync(OwnerRoute, "POST", access);

        Assert.Equal(403, run.StatusCode);
        Assert.Equal(expected.Body, run.Body);
        Assert.Equal(expected.ContentType, run.ContentType);
        Assert.Equal("{\"error\":\"Forbidden\"}", System.Text.Encoding.UTF8.GetString(run.Body));

        Assert.Equal(["TenantOwner"], access.Calls);
        Assert.DoesNotContain("IsTenantMember", access.Calls);
        Assert.DoesNotContain("CanAccessTenant", access.Calls);

        Assert.Null(run.FactsTenantId);
    }

    [Fact(DisplayName = "the owner-gated route consults ONLY TenantOwner — never ANDed or ORed with CanAccessTenant")]
    public async Task Owner_gated_route_admits_on_TenantOwner_alone()
    {
        var access = new RecordingAccess(owner: Uid, isMember: false, canAccess: false);

        var run = await InvokeAsync(OwnerRoute, "POST", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("created:" + TenantId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["TenantOwner"], access.Calls);
        Assert.Equal(TenantId, run.FactsTenantId);
    }

    [Fact(DisplayName = "[RequireTenantMember] REPLACES the default predicate — admits on IsTenantMember alone, even when CanAccessTenant would deny")]
    public async Task Member_gated_route_admits_on_IsTenantMember_alone()
    {
        var access = new RecordingAccess(owner: OtherUid, isMember: true, canAccess: false);

        var run = await InvokeAsync(MemberRoute, "POST", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("joined:" + TenantId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["IsTenantMember"], access.Calls);
        Assert.DoesNotContain("CanAccessTenant", access.Calls);
        Assert.DoesNotContain("TenantOwner", access.Calls);
        Assert.Equal(TenantId, run.FactsTenantId);
    }

    [Fact(DisplayName = "the member-gated route denies a caller who is not a member")]
    public async Task Member_gated_route_denies_a_non_member()
    {
        var access = new RecordingAccess(owner: OtherUid, isMember: false, canAccess: true);

        var run = await InvokeAsync(MemberRoute, "POST", access);

        Assert.Equal(403, run.StatusCode);
        Assert.Equal(["IsTenantMember"], access.Calls);
        Assert.Null(run.FactsTenantId);
    }

    [Fact(DisplayName = "a sibling action without either attribute still runs the default CanAccessTenant predicate")]
    public async Task Unattributed_sibling_keeps_the_default_predicate()
    {
        var access = new RecordingAccess(owner: OtherUid, isMember: false, canAccess: true);

        var run = await InvokeAsync(DefaultRoute, "GET", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("listed:" + TenantId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanAccessTenant"], access.Calls);
        Assert.DoesNotContain("TenantOwner", access.Calls);
        Assert.DoesNotContain("IsTenantMember", access.Calls);
    }

    [Fact(DisplayName = "an anonymous request to an owner-gated route is 401'd before the gate")]
    public async Task Anonymous_request_is_401_and_never_reaches_the_gate()
    {
        var access = new RecordingAccess(owner: Uid, isMember: true, canAccess: true);

        var run = await InvokeAsync(OwnerRoute, "POST", access, authenticated: false);

        Assert.Equal(401, run.StatusCode);
        Assert.Empty(access.Calls);
        Assert.Null(run.FactsTenantId);
    }

    public static TheoryData<string, string> InertOwnerShapes() => new()
    {
        {
            "no {tenantId} token on the combined route",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace PredicateInert;
            [ApiController("plain")]
            public class NoTokenController
            {
                [Post("things")]
                [RequireTenantOwner]
                public Task<IResult> Create([CurrentUser] Guid userId) => Task.FromResult(Results.Ok());
            }
            """
        },
        {
            "the controller opted out with SkipResourceGates = true",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace PredicateInert;
            [ApiController("tenants/{tenantId}/things", SkipResourceGates = true)]
            public class SkippedController
            {
                [Post("")]
                [RequireTenantOwner]
                public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => Task.FromResult(Results.Ok());
            }
            """
        },
        {
            "the action is not authenticated (no [CurrentUser], no [Authorize], no [RequirePermission])",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace PredicateInert;
            [ApiController("tenants/{tenantId}/things")]
            public class AnonymousController
            {
                [Post("")]
                [RequireTenantOwner]
                public Task<IResult> Create(Guid tenantId) => Task.FromResult(Results.Ok());
            }
            """
        },
    };

    [Theory(DisplayName = "APILITE020 fails the build when [RequireTenantOwner] cannot take effect")]
    [MemberData(nameof(InertOwnerShapes))]
    public void Inert_RequireTenantOwner_reports_APILITE020(string label, string source)
    {
        var diagnostics = Build("PredicateInert", source, declarations: TenantDeclarations.Owning).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE020").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE020 for '{label}', got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("Create", reported[0].GetMessage());
        Assert.Contains("[RequireTenantOwner]", reported[0].GetMessage());
    }

    [Fact(DisplayName = "APILITE020 also fails the build for an inert [RequireTenantMember] — the diagnostic is not owner-only")]
    public void Inert_RequireTenantMember_reports_APILITE020()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace PredicateInert;
            [ApiController("plain")]
            public class NoTokenMemberController
            {
                [Post("things")]
                [RequireTenantMember]
                public Task<IResult> Create([CurrentUser] Guid userId) => Task.FromResult(Results.Ok());
            }
            """;

        var diagnostics = Build("PredicateInert", source, declarations: TenantDeclarations.Owning).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE020").ToList();
        Assert.Single(reported);
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("[RequireTenantMember]", reported[0].GetMessage());
    }

    [Fact(DisplayName = "APILITE021 fails the build when one action carries both [RequireTenantOwner] and [RequireTenantMember]")]
    public void Both_attributes_on_one_action_reports_APILITE021()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace PredicateInert;
            [ApiController("tenants/{tenantId}/things")]
            public class BothController
            {
                [Post("")]
                [RequireTenantOwner]
                [RequireTenantMember]
                public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => Task.FromResult(Results.Ok());
            }
            """;

        var diagnostics = Build("PredicateInert", source, declarations: TenantDeclarations.Owning).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE021").ToList();
        Assert.Single(reported);
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("Create", reported[0].GetMessage());
    }

    [Fact(DisplayName = "the legal shape reports no APILITE020/APILITE021")]
    public void The_legal_shape_reports_no_diagnostic()
    {
        var diagnostics =
            Build("PredicateHarness", HarnessSource, declarations: TenantDeclarations.Owning).GeneratorDiagnostics;

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE020");
        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE021");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void The_emitted_hook_carries_exactly_one_predicate_per_action()
    {
        _ = Loaded.Value;
        var emitted = Generated.Value.Source;

        Assert.Equal(
            1, Count(emitted, "await __tenantIdAccess.TenantOwner(global::System.Guid.Parse(__uid), __tenantId)"));
        Assert.Equal(
            1, Count(emitted, "await __tenantIdAccess.IsTenantMember(global::System.Guid.Parse(__uid), __tenantId)"));
        Assert.Equal(
            1, Count(emitted, "await __tenantIdAccess.CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId)"));
        Assert.Equal(3, Count(emitted, "global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId = __tenantId;"));
        Assert.DoesNotContain("CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId) || ", emitted);
        Assert.DoesNotContain("CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId) && ", emitted);
        Assert.DoesNotContain("IsTenantMember(global::System.Guid.Parse(__uid), __tenantId) || ", emitted);
    }

    private static int Count(string haystack, string needle)
    {
        var n = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private sealed record Run(int StatusCode, byte[] Body, string? ContentType, Guid? FactsTenantId);

    private static async Task<Run> InvokeAsync(string route, string verb, RecordingAccess access, bool authenticated = true)
    {
        var services = BaseServices(authenticated ? Uid.ToString() : null);
        services.AddSingleton<IAuthorizer>(new UnusedAuthorizer());
        services.AddSingleton<ITenantAccess>(access);
        var sp = services.BuildServiceProvider();

        var endpoints = Endpoints(Loaded.Value, sp);
        Assert.Equal(3, endpoints.Count);
        var endpoint = endpoints.Single(e => e.RoutePattern.RawText == route
            && e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(verb));

        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Method = verb;
        foreach (var p in endpoint.RoutePattern.Parameters)
            ctx.Request.RouteValues[p.Name] = TenantId.ToString();

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Run(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType, RequestFacts.Of(ctx).TenantId);
    }

    private sealed class UnusedAuthorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            throw new NotSupportedException("no action in this harness declares [RequirePermission]");
    }

    private sealed class RecordingAccess(Guid owner, bool isMember, bool canAccess) : ITenantAccess
    {
        public List<string> Calls { get; } = [];

        public Task<Guid?> TenantOwner(Guid id)
        {
            Calls.Add(nameof(TenantOwner));
            return Task.FromResult<Guid?>(owner);
        }

        public Task<bool> IsTenantMember(Guid userId, Guid tenantId)
        {
            Calls.Add(nameof(IsTenantMember));
            return Task.FromResult(isMember);
        }

        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId)
        {
            Calls.Add(nameof(CanAccessTenant));
            return Task.FromResult(canAccess);
        }

        public Task<bool> HasPermission(Guid u, Guid w, string p) => throw new NotSupportedException(nameof(HasPermission));
        public Task<bool> CanAccessScope(Guid u, Guid p) => throw new NotSupportedException(nameof(CanAccessScope));
        public Task<Guid?> ScopeTenantId(Guid p) => throw new NotSupportedException(nameof(ScopeTenantId));
        public Task<bool> CanMutateScope(Guid u, Guid p) => throw new NotSupportedException(nameof(CanMutateScope));
    }
}
