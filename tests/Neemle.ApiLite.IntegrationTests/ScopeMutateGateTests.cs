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
public class ScopeMutateGateTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ScopeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string WriteRoute = "/api/v1/scopes/{scopeId}/things";
    private const string ReadRoute = "/api/v1/scopes/{scopeId}/things/list";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ScopeMutateHarness;

        [ApiController("scopes/{scopeId}/things")]
        public class HarnessController
        {
            [Post("")]
            [RequireScopeMutate]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("created:" + scopeId, "text/plain"));

            [Get("list")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("listed:" + scopeId, "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated =
        new(() => Build("ScopeMutateHarness", HarnessSource, declarations: TenantDeclarations.Access));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Fact(DisplayName = "[RequireScopeMutate] REPLACES the read predicate — a reader who cannot mutate is denied")]
    public async Task Attributed_route_denies_a_caller_who_passes_CanAccessScope_but_fails_CanMutateScope()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: false);
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), new ServiceCollection().AddLogging().BuildServiceProvider());

        var run = await InvokeAsync(WriteRoute, "POST", access);

        Assert.Equal(403, run.StatusCode);
        Assert.Equal(expected.Body, run.Body);
        Assert.Equal(expected.ContentType, run.ContentType);
        Assert.Equal("{\"error\":\"Forbidden\"}", System.Text.Encoding.UTF8.GetString(run.Body));

        Assert.Equal(["CanMutateScope"], access.Calls);
        Assert.DoesNotContain("CanAccessScope", access.Calls);

        Assert.Null(run.FactsScopeId);
        Assert.Null(run.FactsTenantId);
    }

    [Fact(DisplayName = "the attributed route consults ONLY CanMutateScope — never ANDed with the read predicate")]
    public async Task Attributed_route_admits_on_CanMutateScope_alone()
    {
        var access = new RecordingAccess(canAccess: false, canMutate: true);

        var run = await InvokeAsync(WriteRoute, "POST", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("created:" + ScopeId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanMutateScope", "ScopeTenantId"], access.Calls);
    }

    [Fact(DisplayName = "a sibling action without the attribute still runs CanAccessScope")]
    public async Task Unattributed_sibling_on_the_same_controller_keeps_the_read_predicate()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: false);

        var run = await InvokeAsync(ReadRoute, "GET", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("listed:" + ScopeId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanAccessScope", "ScopeTenantId"], access.Calls);
        Assert.DoesNotContain("CanMutateScope", access.Calls);
    }

    [Fact(DisplayName = "a granted call through the mutate gate still stamps BOTH RequestFacts ids")]
    public async Task Granted_call_through_the_mutate_gate_stamps_ScopeId_and_TenantId()
    {
        var run = await InvokeAsync(WriteRoute, "POST", new RecordingAccess(canAccess: false, canMutate: true));

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(ScopeId, run.FactsScopeId);
        Assert.Equal(TenantId, run.FactsTenantId);
        Assert.Equal("created:" + ScopeId, System.Text.Encoding.UTF8.GetString(run.Body));
    }

    [Fact(DisplayName = "the read arm stamps the same two facts — the stamps are outside the predicate choice")]
    public async Task Both_predicate_arms_stamp_the_same_facts()
    {
        var write = await InvokeAsync(WriteRoute, "POST", new RecordingAccess(canAccess: false, canMutate: true));
        var read = await InvokeAsync(ReadRoute, "GET", new RecordingAccess(canAccess: true, canMutate: false));

        Assert.Equal(write.FactsScopeId, read.FactsScopeId);
        Assert.Equal(write.FactsTenantId, read.FactsTenantId);
        Assert.Equal(ScopeId, read.FactsScopeId);
        Assert.Equal(TenantId, read.FactsTenantId);
    }

    [Fact(DisplayName = "an anonymous request to the mutate-gated route is 401'd before the gate")]
    public async Task Anonymous_request_is_401_and_never_reaches_the_gate()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: true);

        var run = await InvokeAsync(WriteRoute, "POST", access, authenticated: false);

        Assert.Equal(401, run.StatusCode);
        Assert.Empty(access.Calls);
        Assert.Null(run.FactsScopeId);
        Assert.Null(run.FactsTenantId);
    }

    public static TheoryData<string, string> InertShapes() => new()
    {
        {
            "no {scopeId} token on the combined route",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace ScopeMutateInert;
            [ApiController("plain")]
            public class NoTokenController
            {
                [Post("things")]
                [RequireScopeMutate]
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
            namespace ScopeMutateInert;
            [ApiController("scopes/{scopeId}/things", SkipResourceGates = true)]
            public class SkippedController
            {
                [Post("")]
                [RequireScopeMutate]
                public Task<IResult> Create([CurrentUser] Guid userId, Guid scopeId) => Task.FromResult(Results.Ok());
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
            namespace ScopeMutateInert;
            [ApiController("scopes/{scopeId}/things")]
            public class AnonymousController
            {
                [Post("")]
                [RequireScopeMutate]
                public Task<IResult> Create(Guid scopeId) => Task.FromResult(Results.Ok());
            }
            """
        },
    };

    [Theory(DisplayName = "APILITE004 fails the build when [RequireScopeMutate] cannot take effect")]
    [MemberData(nameof(InertShapes))]
    public void Inert_RequireScopeMutate_reports_APILITE004(string label, string source)
    {
        var diagnostics =
            Build("ScopeMutateInert", source, declarations: TenantDeclarations.Access).GeneratorDiagnostics;

        var reported = diagnostics.Where(d => d.Id == "APILITE004").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE004 for '{label}', got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        Assert.Contains("Create", reported[0].GetMessage());
    }

    [Fact(DisplayName = "the legal shape reports no APILITE004")]
    public void The_legal_shape_reports_no_diagnostic()
    {
        var diagnostics =
            Build("ScopeMutateHarness", HarnessSource, declarations: TenantDeclarations.Access).GeneratorDiagnostics;

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE004");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void The_emitted_hook_carries_exactly_one_predicate_per_action()
    {
        _ = Loaded.Value;
        var emitted = Generated.Value.Source;

        Assert.Equal(
            1, Count(emitted, "await __scopeIdAccess.CanMutateScope(global::System.Guid.Parse(__uid), __scopeId)"));
        Assert.Equal(
            1, Count(emitted, "await __scopeIdAccess.CanAccessScope(global::System.Guid.Parse(__uid), __scopeId)"));
        Assert.Equal(2, Count(emitted, "global::Neemle.ApiLite.RequestFacts.Of(ctx).ScopeId = __scopeId;"));
        Assert.Equal(2, Count(emitted, "await __scopeIdAccess.ScopeTenantId(__scopeId)"));
        Assert.DoesNotContain("CanAccessScope(global::System.Guid.Parse(__uid), __scopeId) || ", emitted);
        Assert.DoesNotContain("CanMutateScope(global::System.Guid.Parse(__uid), __scopeId) || ", emitted);
        Assert.DoesNotContain("CanAccessScope(global::System.Guid.Parse(__uid), __scopeId) && ", emitted);
    }

    private static int Count(string haystack, string needle)
    {
        var n = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private sealed record Run(int StatusCode, byte[] Body, string? ContentType, Guid? FactsScopeId, Guid? FactsTenantId);

    private static async Task<Run> InvokeAsync(string route, string verb, RecordingAccess access, bool authenticated = true)
    {
        var services = BaseServices(authenticated ? Uid.ToString() : null);
        services.AddSingleton<IAuthorizer>(new UnusedAuthorizer());
        services.AddSingleton<ITenantAccess>(access);
        var sp = services.BuildServiceProvider();

        var endpoints = Endpoints(Loaded.Value, sp);
        Assert.Equal(2, endpoints.Count);
        var endpoint = endpoints.Single(e => e.RoutePattern.RawText == route
            && e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(verb));

        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Method = verb;
        foreach (var p in endpoint.RoutePattern.Parameters)
            ctx.Request.RouteValues[p.Name] = ScopeId.ToString();

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Run(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType,
            RequestFacts.Of(ctx).ScopeId, RequestFacts.Of(ctx).TenantId);
    }

    private sealed class UnusedAuthorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            throw new NotSupportedException("no action in this harness declares [RequirePermission]");
    }

    private sealed class RecordingAccess(bool canAccess, bool canMutate) : ITenantAccess
    {
        public List<string> Calls { get; } = [];

        public Task<bool> CanAccessScope(Guid userId, Guid scopeId)
        {
            Calls.Add(nameof(CanAccessScope));
            return Task.FromResult(canAccess);
        }

        public Task<bool> CanMutateScope(Guid userId, Guid scopeId)
        {
            Calls.Add(nameof(CanMutateScope));
            return Task.FromResult(canMutate);
        }

        public Task<Guid?> ScopeTenantId(Guid scopeId)
        {
            Calls.Add(nameof(ScopeTenantId));
            return Task.FromResult<Guid?>(TenantId);
        }

        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(CanAccessTenant));
        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
    }
}
