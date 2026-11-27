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
public class ProjectMutateGateTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string WriteRoute = "/api/v1/projects/{projectId}/things";
    private const string ReadRoute = "/api/v1/projects/{projectId}/things/list";

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ProjectMutateHarness;

        [ApiController("projects/{projectId}/things")]
        public class HarnessController
        {
            [Post("")]
            [RequireProjectMutate]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid projectId) =>
                Task.FromResult(Results.Text("created:" + projectId, "text/plain"));

            [Get("list")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid projectId) =>
                Task.FromResult(Results.Text("listed:" + projectId, "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("ProjectMutateHarness", HarnessSource));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Fact(DisplayName = "[RequireProjectMutate] REPLACES the read predicate — a reader who cannot mutate is denied")]
    public async Task Attributed_route_denies_a_caller_who_passes_CanAccessProject_but_fails_CanMutateProject()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: false);
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), new ServiceCollection().AddLogging().BuildServiceProvider());

        var run = await InvokeAsync(WriteRoute, "POST", access);

        Assert.Equal(403, run.StatusCode);
        Assert.Equal(expected.Body, run.Body);
        Assert.Equal(expected.ContentType, run.ContentType);
        Assert.Equal("{\"error\":\"Forbidden\"}", System.Text.Encoding.UTF8.GetString(run.Body));

        Assert.Equal(["CanMutateProject"], access.Calls);
        Assert.DoesNotContain("CanAccessProject", access.Calls);

        Assert.Null(run.FactsProjectId);
        Assert.Null(run.FactsTenantId);
    }

    [Fact(DisplayName = "the attributed route consults ONLY CanMutateProject — never ANDed with the read predicate")]
    public async Task Attributed_route_admits_on_CanMutateProject_alone()
    {
        var access = new RecordingAccess(canAccess: false, canMutate: true);

        var run = await InvokeAsync(WriteRoute, "POST", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("created:" + ProjectId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanMutateProject", "ProjectTenantId"], access.Calls);
    }

    [Fact(DisplayName = "a sibling action without the attribute still runs CanAccessProject")]
    public async Task Unattributed_sibling_on_the_same_controller_keeps_the_read_predicate()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: false);

        var run = await InvokeAsync(ReadRoute, "GET", access);

        Assert.Equal(200, run.StatusCode);
        Assert.Equal("listed:" + ProjectId, System.Text.Encoding.UTF8.GetString(run.Body));
        Assert.Equal(["CanAccessProject", "ProjectTenantId"], access.Calls);
        Assert.DoesNotContain("CanMutateProject", access.Calls);
    }

    [Fact(DisplayName = "a granted call through the mutate gate still stamps BOTH RequestFacts ids")]
    public async Task Granted_call_through_the_mutate_gate_stamps_ProjectId_and_TenantId()
    {
        var run = await InvokeAsync(WriteRoute, "POST", new RecordingAccess(canAccess: false, canMutate: true));

        Assert.Equal(200, run.StatusCode);
        Assert.Equal(ProjectId, run.FactsProjectId);
        Assert.Equal(TenantId, run.FactsTenantId);
        Assert.Equal("created:" + ProjectId, System.Text.Encoding.UTF8.GetString(run.Body));
    }

    [Fact(DisplayName = "the read arm stamps the same two facts — the stamps are outside the predicate choice")]
    public async Task Both_predicate_arms_stamp_the_same_facts()
    {
        var write = await InvokeAsync(WriteRoute, "POST", new RecordingAccess(canAccess: false, canMutate: true));
        var read = await InvokeAsync(ReadRoute, "GET", new RecordingAccess(canAccess: true, canMutate: false));

        Assert.Equal(write.FactsProjectId, read.FactsProjectId);
        Assert.Equal(write.FactsTenantId, read.FactsTenantId);
        Assert.Equal(ProjectId, read.FactsProjectId);
        Assert.Equal(TenantId, read.FactsTenantId);
    }

    [Fact(DisplayName = "an anonymous request to the mutate-gated route is 401'd before the gate")]
    public async Task Anonymous_request_is_401_and_never_reaches_the_gate()
    {
        var access = new RecordingAccess(canAccess: true, canMutate: true);

        var run = await InvokeAsync(WriteRoute, "POST", access, authenticated: false);

        Assert.Equal(401, run.StatusCode);
        Assert.Empty(access.Calls);
        Assert.Null(run.FactsProjectId);
        Assert.Null(run.FactsTenantId);
    }

    public static TheoryData<string, string> InertShapes() => new()
    {
        {
            "no {projectId} token on the combined route",
            """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace ProjectMutateInert;
            [ApiController("plain")]
            public class NoTokenController
            {
                [Post("things")]
                [RequireProjectMutate]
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
            namespace ProjectMutateInert;
            [ApiController("projects/{projectId}/things", SkipTenantResolution = true)]
            public class SkippedController
            {
                [Post("")]
                [RequireProjectMutate]
                public Task<IResult> Create([CurrentUser] Guid userId, Guid projectId) => Task.FromResult(Results.Ok());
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
            namespace ProjectMutateInert;
            [ApiController("projects/{projectId}/things")]
            public class AnonymousController
            {
                [Post("")]
                [RequireProjectMutate]
                public Task<IResult> Create(Guid projectId) => Task.FromResult(Results.Ok());
            }
            """
        },
    };

    [Theory(DisplayName = "APILITE004 fails the build when [RequireProjectMutate] cannot take effect")]
    [MemberData(nameof(InertShapes))]
    public void Inert_RequireProjectMutate_reports_APILITE004(string label, string source)
    {
        var diagnostics = Build("ProjectMutateInert", source).GeneratorDiagnostics;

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
        var diagnostics = Build("ProjectMutateHarness", HarnessSource).GeneratorDiagnostics;

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE004");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void The_emitted_hook_carries_exactly_one_predicate_per_action()
    {
        _ = Loaded.Value;
        var emitted = Generated.Value.Source;

        Assert.Equal(1, Count(emitted, "await __access.CanMutateProject(global::System.Guid.Parse(__uid), __pjId)"));
        Assert.Equal(1, Count(emitted, "await __access.CanAccessProject(global::System.Guid.Parse(__uid), __pjId)"));
        Assert.Equal(2, Count(emitted, "global::Neemle.ApiLite.RequestFacts.Of(ctx).ProjectId = __pjId;"));
        Assert.Equal(2, Count(emitted, "await __access.ProjectTenantId(__pjId)"));
        Assert.DoesNotContain("CanAccessProject(global::System.Guid.Parse(__uid), __pjId) || ", emitted);
        Assert.DoesNotContain("CanMutateProject(global::System.Guid.Parse(__uid), __pjId) || ", emitted);
        Assert.DoesNotContain("CanAccessProject(global::System.Guid.Parse(__uid), __pjId) && ", emitted);
    }

    private static int Count(string haystack, string needle)
    {
        var n = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    private sealed record Run(int StatusCode, byte[] Body, string? ContentType, Guid? FactsProjectId, Guid? FactsTenantId);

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
            ctx.Request.RouteValues[p.Name] = ProjectId.ToString();

        var body = new MemoryStream();
        ctx.Response.Body = body;
        await endpoint.RequestDelegate!(ctx);

        return new Run(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType,
            RequestFacts.Of(ctx).ProjectId, RequestFacts.Of(ctx).TenantId);
    }

    private sealed class UnusedAuthorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? workspaceId) =>
            throw new NotSupportedException("no action in this harness declares [RequirePermission]");
    }

    private sealed class RecordingAccess(bool canAccess, bool canMutate) : ITenantAccess
    {
        public List<string> Calls { get; } = [];

        public Task<bool> CanAccessProject(Guid userId, Guid projectId)
        {
            Calls.Add(nameof(CanAccessProject));
            return Task.FromResult(canAccess);
        }

        public Task<bool> CanMutateProject(Guid userId, Guid projectId)
        {
            Calls.Add(nameof(CanMutateProject));
            return Task.FromResult(canMutate);
        }

        public Task<Guid?> ProjectTenantId(Guid projectId)
        {
            Calls.Add(nameof(ProjectTenantId));
            return Task.FromResult<Guid?>(TenantId);
        }

        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(CanAccessTenant));
        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
    }
}
