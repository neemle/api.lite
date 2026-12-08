using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class TenantOwnerOrPermissionGateTests
{
    private static readonly Guid Owner = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid PermissionHolder = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly Guid Stranger = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private const string PermissionKey = "fixture.compound.manage";
    private const string CompoundRoute = "/api/v1/tenants/{tenantId}/company";
    private const string DefaultRoute = "/api/v1/tenants/{tenantId}/company/list";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace CompoundHarness;

        [ApiController("tenants/{tenantId}/company")]
        public class HarnessController
        {
            [Get("")]
            [RequireTenantOwnerOrPermission("fixture.compound.manage")]
            public Task<IResult> Get([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("got:" + tenantId, "text/plain"));

            [Get("list")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("listed:" + tenantId, "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("CompoundHarness", HarnessSource));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Fact(DisplayName = "[RequireTenantOwnerOrPermission] admits the tenant owner alone — the permission disjunct is never consulted")]
    public async Task Owner_is_admitted_and_permission_is_never_consulted()
    {
        var access = new RecordingAccess(owner: Owner, hasPermission: false, isMember: false, canAccess: false);

        var run = await InvokeAsync(Owner, access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("got:" + TenantId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["TenantOwner"], access.Calls);
        Assert.DoesNotContain("HasPermission", access.Calls);
        Assert.Equal(TenantId, run.FactsTenantId);
    }

    [Fact(DisplayName = "[RequireTenantOwnerOrPermission] admits a non-owner who holds the named permission — proving the disjunct actually runs")]
    public async Task NonOwner_with_permission_is_admitted()
    {
        var access = new RecordingAccess(owner: Owner, hasPermission: true, isMember: false, canAccess: false);

        var run = await InvokeAsync(PermissionHolder, access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(["TenantOwner", "HasPermission"], access.Calls);
        Assert.Equal([(PermissionHolder, TenantId, PermissionKey)], access.PermissionCalls);
        Assert.Equal(TenantId, run.FactsTenantId);
    }

    [Fact(DisplayName = "[RequireTenantOwnerOrPermission] denies a caller who is neither the owner nor a permission holder")]
    public async Task Neither_owner_nor_permission_is_denied()
    {
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), new ServiceCollection().AddLogging().BuildServiceProvider());
        var access = new RecordingAccess(owner: Owner, hasPermission: false, isMember: false, canAccess: true);

        var run = await InvokeAsync(Stranger, access);

        Assert.Equal(403, run.StatusCode);
        Assert.Equal(expected.Body, run.Body);
        Assert.Equal(["TenantOwner", "HasPermission"], access.Calls);
        Assert.Equal([(Stranger, TenantId, PermissionKey)], access.PermissionCalls);
        Assert.Null(run.FactsTenantId);
    }

    [Fact(DisplayName = "a sibling action without the attribute still runs the default CanAccessTenant predicate")]
    public async Task Unattributed_sibling_keeps_the_default_predicate()
    {
        var access = new RecordingAccess(owner: Stranger, hasPermission: false, isMember: false, canAccess: true);

        var run = await InvokeAsync(Stranger, access, route: DefaultRoute);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("listed:" + TenantId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanAccessTenant"], access.Calls);
    }

    [Fact(DisplayName = "an anonymous request to the compound-gated route is 401'd before the gate runs")]
    public async Task Anonymous_request_is_401_and_never_reaches_the_gate()
    {
        var access = new RecordingAccess(owner: Owner, hasPermission: true, isMember: false, canAccess: true);

        var run = await InvokeAsync(caller: null, access);

        Assert.Equal(401, run.StatusCode);
        Assert.Empty(access.Calls);
        Assert.Null(run.FactsTenantId);
    }

    public static TheoryData<string, string> InertShapes() => new()
    {
        {
            "no {tenantId} token on the combined route",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace CompoundInert;
            [ApiController("plain")]
            public class NoTokenController
            {
                [Post("things")]
                [RequireTenantOwnerOrPermission("fixture.compound.manage")]
                public Task<IResult> Create([CurrentUser] Guid userId) => Task.FromResult(Results.Ok());
            }
            """
        },
        {
            "the controller opted out with SkipTenantResolution = true",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace CompoundInert;
            [ApiController("tenants/{tenantId}/things", SkipTenantResolution = true)]
            public class SkippedController
            {
                [Post("")]
                [RequireTenantOwnerOrPermission("fixture.compound.manage")]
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
            namespace CompoundInert;
            [ApiController("tenants/{tenantId}/things")]
            public class AnonymousController
            {
                [Post("")]
                [RequireTenantOwnerOrPermission("fixture.compound.manage")]
                public Task<IResult> Create(Guid tenantId) => Task.FromResult(Results.Ok());
            }
            """
        },
    };

    [Theory(DisplayName = "APILITE020 fails the build when [RequireTenantOwnerOrPermission] cannot take effect")]
    [MemberData(nameof(InertShapes))]
    public void Inert_RequireTenantOwnerOrPermission_reports_APILITE020(string label, string source)
    {
        var diagnostics = Build("CompoundInert", source).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE020").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE020 for '{label}', got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("Create", reported[0].GetMessage());
        Assert.Contains("[RequireTenantOwnerOrPermission]", reported[0].GetMessage());
    }

    public static TheoryData<string> ConflictingPairShapes() => new()
    {
        """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace CompoundConflict;
        [ApiController("tenants/{tenantId}/things")]
        public class OwnerAndCompoundController
        {
            [Post("")]
            [RequireTenantOwner]
            [RequireTenantOwnerOrPermission("fixture.compound.manage")]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => Task.FromResult(Results.Ok());
        }
        """,
        """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace CompoundConflict;
        [ApiController("tenants/{tenantId}/things")]
        public class MemberAndCompoundController
        {
            [Post("")]
            [RequireTenantMember]
            [RequireTenantOwnerOrPermission("fixture.compound.manage")]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => Task.FromResult(Results.Ok());
        }
        """,
    };

    [Theory(DisplayName = "APILITE021 fails the build when [RequireTenantOwnerOrPermission] is paired with either of the other two tenant-predicate attributes")]
    [MemberData(nameof(ConflictingPairShapes))]
    public void Compound_attribute_paired_with_another_predicate_reports_APILITE021(string source)
    {
        var diagnostics = Build("CompoundConflict", source).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE021").ToList();
        Assert.Single(reported);
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("Create", reported[0].GetMessage());
    }

    [Fact(DisplayName = "the legal compound shape reports no APILITE020/APILITE021")]
    public void The_legal_shape_reports_no_diagnostic()
    {
        var diagnostics = Build("CompoundHarness", HarnessSource).GeneratorDiagnostics;

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE020");
        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE021");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void The_emitted_hook_carries_exactly_one_combined_predicate_and_the_stamp_survives_both_arms()
    {
        _ = Loaded.Value;
        var emitted = Generated.Value.Source;
        const string ownerHalf = "await __tenantAccess.TenantOwner(__tenantId) != global::System.Guid.Parse(__uid)";
        const string permissionHalf =
            "!await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, "
            + "\"fixture.compound.manage\")";

        Assert.Equal(1, Count(emitted, ownerHalf));
        Assert.Equal(1, Count(emitted, permissionHalf));
        // The permission half ends where the compound expression goes on (a closing parenthesis, ||, &&): not in a
        // longer call chain that merely begins with it (the layout of the old text had a parenthesis to say so).
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(
            emitted, System.Text.RegularExpressions.Regex.Escape(permissionHalf) + @"\s*(?:\)|\|\||&&)"));
        var ownerIndex = emitted.IndexOf(ownerHalf, StringComparison.Ordinal);
        var between = emitted.Substring(ownerIndex + ownerHalf.Length,
            emitted.IndexOf(permissionHalf, StringComparison.Ordinal) - (ownerIndex + ownerHalf.Length));
        Assert.Equal("&&", between.Trim());
        Assert.Equal(1, Count(emitted, "await __tenantAccess.CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId)"));
        Assert.Equal(2, Count(emitted, "global::Neemle.ApiLite.RequestFacts.Of(ctx).TenantId = __tenantId;"));
        Assert.DoesNotContain(permissionHalf + " || ", emitted);
    }

    private static int Count(string haystack, string needle)
    {
        var n = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private sealed record Run(int StatusCode, byte[] Body, string? ContentType, Guid? FactsTenantId);

    private static async Task<Run> InvokeAsync(Guid? caller, RecordingAccess access, string route = CompoundRoute)
    {
        var services = BaseServices(caller?.ToString());
        services.AddSingleton<IAuthorizer>(new UnusedAuthorizer());
        services.AddSingleton<ITenantAccess>(access);
        var sp = services.BuildServiceProvider();

        var endpoint = EndpointFor(Loaded.Value, route, sp, expectedCount: 2);

        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Method = "GET";
        foreach (var p in endpoint.RoutePattern.Parameters)
            ctx.Request.RouteValues[p.Name] = TenantId.ToString();

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Run(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType, RequestFacts.Of(ctx).TenantId);
    }

    private sealed class UnusedAuthorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId) =>
            throw new NotSupportedException("no action in this harness declares [RequirePermission]");
    }

    private sealed class RecordingAccess(Guid owner, bool hasPermission, bool isMember, bool canAccess) : ITenantAccess
    {
        public List<string> Calls { get; } = [];
        public List<(Guid ActorUserId, Guid TenantId, string Permission)> PermissionCalls { get; } = [];

        public Task<Guid?> TenantOwner(Guid id)
        {
            Calls.Add(nameof(TenantOwner));
            return Task.FromResult<Guid?>(owner);
        }

        public Task<bool> HasPermission(Guid u, Guid w, string p)
        {
            Calls.Add(nameof(HasPermission));
            PermissionCalls.Add((u, w, p));
            return Task.FromResult(hasPermission);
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

        public Task<bool> CanAccessScope(Guid u, Guid p) => throw new NotSupportedException(nameof(CanAccessScope));
        public Task<Guid?> ScopeTenantId(Guid p) => throw new NotSupportedException(nameof(ScopeTenantId));
        public Task<bool> CanMutateScope(Guid u, Guid p) => throw new NotSupportedException(nameof(CanMutateScope));
    }
}
