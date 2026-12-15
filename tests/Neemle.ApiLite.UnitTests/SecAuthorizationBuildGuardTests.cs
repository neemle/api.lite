using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, authorization escalation by construction: a declaration whose protection could not take effect (a
// permission or tenant predicate with no gate to run it, an MCP tool nobody classified) is a build ERROR, never a
// silently open endpoint. Each source below is the smallest declaration that would otherwise be left unprotected.
[Trait("Layer", "Unit")]
public sealed class SecAuthorizationBuildGuardTests
{
    private const string Usings = "using System; using System.Threading.Tasks; using Microsoft.AspNetCore.Http; "
        + "using Neemle.ApiLite;\n";

    private const string Ok = "Task.FromResult(Results.Ok())";

    public static TheoryData<string, string, string> RestMisuse => new()
    {
        {
            "APILITE019", "a permission on a route that carries no tenant or scope token",
            "[ApiController(\"tenant\")] public class C { [Get(\"things\")] [RequirePermission(\"harness.unknown\")] "
            + "public Task<IResult> List([CurrentUser] Guid userId) => " + Ok + "; }"
        },
        {
            "APILITE020", "[RequireTenantOwner] on a route with no tenant token",
            "[ApiController(\"things\")] public class C { [Post(\"\")] [RequireTenantOwner] "
            + "public Task<IResult> Create([CurrentUser] Guid userId) => " + Ok + "; }"
        },
        {
            "APILITE021", "two tenant predicates on one action",
            "[ApiController(\"tenants/{tenantId}/things\")] public class C { [Post(\"\")] [RequireTenantOwner] "
            + "[RequireTenantMember] public Task<IResult> Create([CurrentUser] Guid userId, Guid tenantId) => "
            + Ok + "; }"
        },
        {
            "APILITE004", "[RequireScopeMutate] on a route with no scope token",
            "[ApiController(\"things\")] public class C { [Put(\"{id}\")] [RequireScopeMutate] "
            + "public Task<IResult> Write([CurrentUser] Guid userId, Guid id) => " + Ok + "; }"
        },
        {
            "APILITE002", "both a tenant and a scope token on one route",
            "[ApiController(\"tenants/{tenantId}/scopes/{scopeId}\")] public class C { [Get(\"\")] "
            + "public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId, Guid scopeId) => " + Ok + "; }"
        },
    };

    public static TheoryData<string, string> OpenTenantRoutes => new()
    {
        {
            "a tenant route with no authentication declared",
            "[ApiController(\"tenants/{tenantId}/things\")] public class C { [Get(\"\")] "
            + "public Task<IResult> List(Guid tenantId) => " + Ok + "; }"
        },
        {
            "a scope route with no authentication declared",
            "[ApiController(\"scopes/{scopeId}/items\")] public class C { [Get(\"\")] "
            + "public Task<IResult> List(Guid scopeId) => " + Ok + "; }"
        },
    };

    [Theory(DisplayName = "[SEC][UC-005] a route that names a tenant or scope token but declares no authentication "
                          + "(no [Authorize], [RequirePermission] or [CurrentUser]) is a build ERROR: no tenant "
                          + "route is left open to an anonymous caller")]
    [MemberData(nameof(OpenTenantRoutes))]
    public void An_unauthenticated_tenant_route_is_a_build_error(string what, string declaration)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SecOpenTenant", Usings + TenantDeclarations.Owning + declaration,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE040");
        Assert.True(reported.Severity == DiagnosticSeverity.Error, what);
    }

    public static TheoryData<string, string, string> GatedTenantRoutes => new()
    {
        {
            "a method [Authorize]",
            "[ApiController(\"tenants/{tenantId}/things\")] public class C { [Get(\"\")] [Authorize] "
            + "public Task<IResult> List(Guid tenantId) => " + Ok + "; }",
            "CanAccessTenant"
        },
        {
            "a [CurrentUser] parameter",
            "[ApiController(\"tenants/{tenantId}/things\")] public class C { [Get(\"\")] "
            + "public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) => " + Ok + "; }",
            "CanAccessTenant"
        },
        {
            "a class [Authorize]",
            "[ApiController(\"scopes/{scopeId}/items\")] [Authorize] public class C { [Get(\"\")] "
            + "public Task<IResult> List(Guid scopeId) => " + Ok + "; }",
            "CanAccessScope"
        },
    };

    [Theory(DisplayName = "[SEC][UC-005] the same tenant or scope route with a gate (a method [Authorize], a "
                          + "[CurrentUser] parameter or a class [Authorize]) compiles, so the error above is the "
                          + "missing gate and not the token")]
    [MemberData(nameof(GatedTenantRoutes))]
    public void A_gated_tenant_route_is_not_refused(string gate, string declaration, string hook)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SecGatedTenant", Usings + TenantDeclarations.Owning + declaration,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.True(
            run.Text("ApiLite.Endpoints.g.cs").Contains(hook, StringComparison.Ordinal),
            "the endpoint with " + gate + " calls " + hook);
    }

    [Theory(DisplayName = "[SEC][UC-005] a gate attribute that could not take effect fails the build with an ERROR, "
                          + "so no endpoint is left open by a declaration that looks protected")]
    [MemberData(nameof(RestMisuse))]
    public void A_misdeclared_gate_is_a_build_error(string id, string what, string declaration)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SecGuard", Usings + TenantDeclarations.Owning + declaration, GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == id);
        Assert.True(reported.Severity == DiagnosticSeverity.Error, what);
    }

    private const string Host = "public sealed record Row(string Id); "
        + "public static class V { public static string Render(Row row) => row.Id; } "
        + "[McpToolHost] public partial class H : McpHost;";

    private const string Tool = "[McpTool(\"thing.get\", Description = \"read\", Mask = \"unavailable\", "
        + "View = typeof(V))] [Get(\"{id}\")] public Task<Outcome<Row>> Get(string id) => "
        + "Task.FromResult(Outcome<Row>.Ok(new Row(id)));";

    private const string Where = "Sg.C.Get ([McpTool(\"thing.get\")]): ";

    // The one model every declaring source below declares: it asks Reach and can turn a (kind, id) pair into its own id.
    private static string Declared(string access) =>
        Usings + "using Neemle.ApiLite.Declarations;\n"
        + "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(Sg.Access), Reach = nameof(Sg.Access.Can), "
        + "Resolve = nameof(Sg.Access.Resolve))]\nnamespace Sg; public sealed class Access { public Task<bool> Can("
        + "Guid caller, Guid id) => Task.FromResult(true); public Task<Guid?> Resolve(string kind, string idValue) "
        + "=> Task.FromResult<Guid?>(null); } [ApiController(\"c\")] public class C { " + access + Tool + " } " + Host;

    public static TheoryData<string, string, string> McpMisuse => new()
    {
        {
            "APILITE023", "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = \"not-a-kind\", IdArg = \"id\")]",
            Where + "Resolved kind 'not-a-kind' is not in ResolvableKinds ("
        },
        {
            "APILITE025", "[McpAccess(McpAccessClass.Unscoped)]",
            Where + "an unscoped declaration needs a non-blank Reason stating why no model applies"
        },
        {
            "APILITE024",
            "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"missing\")]",
            Where + "Resolved IdArg 'missing' is not a declared argument. Declared: id."
        },
    };

    [Theory(DisplayName = "[SEC][UC-010] an MCP tool with an unknown resolved kind, an unscoped "
                          + "tool with no reason or a resolved tool naming no argument is a build ERROR with the "
                          + "published text and no tool is emitted")]
    [MemberData(nameof(McpMisuse))]
    public void An_unclassified_mcp_tool_is_a_build_error_and_emits_nothing(string id, string access, string message)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecGuardMcp", Declared(access), GeneratorCompileHarness.PlatformReferences()),
            new McpToolGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == id);
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.StartsWith(message, reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.DoesNotContain("thing.get", run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-010] an MCP tool with no access declaration on a host that declares a model is a "
                        + "build ERROR (APILITE022) and no tool is emitted")]
    public void An_undeclared_mcp_tool_on_a_declaring_host_is_a_build_error_and_emits_nothing()
    {
        var source = Usings + "using Neemle.ApiLite.Declarations;\n"
            + "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(Sg.Access), "
            + "Reach = nameof(Sg.Access.Can))]\nnamespace Sg; public sealed class Access { public Task<bool> Can("
            + "Guid caller, Guid id) => Task.FromResult(true); } [ApiController(\"c\")] public class C { " + Tool
            + " } " + Host;
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecGuardDeclared", source, GeneratorCompileHarness.PlatformReferences()),
            new McpToolGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE022");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.DoesNotContain("thing.get", run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-010] a tool that declares its access and a reason is emitted, so the refusals above "
                        + "are the classification and not a fixture that emits nothing")]
    public void A_classified_mcp_tool_is_emitted()
    {
        var access = "[McpAccess(McpAccessClass.Unscoped, Reason = \"fixture\")]";
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecGuardOk", Declared(access), GeneratorCompileHarness.PlatformReferences()),
            new McpToolGenerator());

        var said = string.Join(" | ", run.Diagnostics.Select(d => d.Id + ": " + d.GetMessage()));
        Assert.True(!run.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error), said);
        Assert.True(run.Text("ApiLite.McpTools.g.cs").Contains("thing.get", StringComparison.Ordinal), said);
    }
}
