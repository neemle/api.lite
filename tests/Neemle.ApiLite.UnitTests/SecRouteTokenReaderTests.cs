using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, authorization escalation by construction: the tenant and scope hooks and the APILITE040 refusal read
// the route template with one reader, so what that reader takes for a token is what the gate protects. It reads the
// template by brace depth (a constraint or a default holds braces of its own), takes a doubled brace as literal text,
// takes an unclosed brace as no token, and takes only the name that follows the opening brace, never a word inside a
// constraint. The route value is matched ignoring case, so every consumer compares token names that way.
[Trait("Layer", "Unit")]
public sealed class SecRouteTokenReaderTests
{
    private const string Usings = "using System; using System.Threading.Tasks; using Microsoft.AspNetCore.Http; "
        + "using Neemle.ApiLite;\n";

    private const string Ok = "Task.FromResult(Results.Ok())";

    public static TheoryData<string, string> Templates => new()
    {
        { "{id}", "id" },
        { "{id:regex(^[0-9]{3}$)}", "id" },
        { "{id:regex(^[0-9]{{3}}$)}", "id" },
        { "a/{page=1}/{size=a{b}c}", "page,size" },
        { "{a:regex(^{1}{tenantId}$)}", "a" },
        { "{{tenantId}}", "" },
        { "a/{{b}}/{c}", "c" },
        { "a/{tenantId", "" },
        { "a/{x/{tenantId}", "" },
        { "a/{tenantId:regex(^[0-9]{3}$)", "" },
        { "{*rest}/{**all}/{opt?}", "rest,all,opt" },
        { "", "" },
    };

    [Theory(DisplayName = "[SEC][UC-005] the route reader takes tokens by brace depth: a constraint or default that "
                          + "holds braces, a doubled brace and an unclosed brace never invent or hide a token")]
    [MemberData(nameof(Templates))]
    public void The_reader_names_the_tokens_of_a_template(string template, string expected) =>
        Assert.Equal(expected, string.Join(",", RouteTokenReader.Names(template)));

    public static TheoryData<string, string, string> CaseVariants => new()
    {
        { "tenants/{TenantID}/things", "TenantID", "CanAccessTenant" },
        { "tenants/{TENANTID}/things", "tenantId", "CanAccessTenant" },
        { "tenants/{tenantid}/things", "tenantId", "CanAccessTenant" },
        { "scopes/{ScopeId}/items", "ScopeId", "CanAccessScope" },
        { "scopes/{SCOPEID:guid}/items", "scopeId", "CanAccessScope" },
    };

    [Theory(DisplayName = "[SEC][UC-005] a tenant or scope token spelled in another case is the same route value, so "
                          + "an open route is the APILITE040 error")]
    [MemberData(nameof(CaseVariants))]
    public void A_case_variant_token_on_an_open_route_is_a_build_error(string route, string parameter, string hook)
    {
        var run = Run("SecCaseOpen", Controller(route, "", parameter));

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE040");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.NotEmpty(hook);
    }

    [Theory(DisplayName = "[SEC][UC-005] the same case variants with [Authorize] run the tenant or scope hook, so "
                          + "the route is gated for the value ASP.NET Core binds")]
    [MemberData(nameof(CaseVariants))]
    public void A_case_variant_token_on_a_gated_route_runs_the_hook(string route, string parameter, string hook)
    {
        var run = Run("SecCaseGated", Controller(route, "[Authorize] ", parameter));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(hook, run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    public static TheoryData<string, string, string> BraceRoutes => new()
    {
        { "tenants/{tenantId:regex(^[0-9]{3}$)}/things", "tenantId", "CanAccessTenant" },
        { "tenants/{tenantId:regex(^[0-9]{{3}}$)}/things", "tenantId", "CanAccessTenant" },
        { "tenants/{tenantId=x{y}z}/things", "tenantId", "CanAccessTenant" },
        { "scopes/{scopeId:regex(^[0-9]{3}$)}/items", "scopeId", "CanAccessScope" },
    };

    [Theory(DisplayName = "[SEC][UC-005] a token whose constraint or default holds braces is still a token: open is "
                          + "the APILITE040 error, gated runs the hook")]
    [MemberData(nameof(BraceRoutes))]
    public void A_token_with_braces_in_its_constraint_is_a_token(string route, string parameter, string hook)
    {
        var open = Run("SecBraceOpen", Controller(route, "", parameter));
        var gated = Run("SecBraceGated", Controller(route, "[Authorize] ", parameter));

        Assert.Single(open.Diagnostics, d => d.Id == "APILITE040");
        Assert.DoesNotContain(gated.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(hook, gated.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    public static TheoryData<string> NoTokenRoutes => new()
    {
        "things/{a:regex(^{1}{tenantId}$)}",
        "things/{{tenantId}}",
        "things/{tenantId",
    };

    [Theory(DisplayName = "[SEC][UC-005] a name inside a constraint, a doubled-brace literal or an unclosed brace is "
                          + "no token: a parameter of that name stays a query parameter and no hook is generated")]
    [MemberData(nameof(NoTokenRoutes))]
    public void Text_that_is_not_a_token_does_not_change_a_parameter_role(string route)
    {
        var open = Run("SecNoTokenOpen", Plain(route, ""));
        var gated = Run("SecNoTokenGated", Plain(route, "[Authorize] "));

        Assert.DoesNotContain(open.Diagnostics, d => d.Id == "APILITE040");
        Assert.DoesNotContain(gated.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("CanAccessTenant", gated.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    public static TheoryData<string> EntityRoutes => new()
    {
        "tenants/{tenantId}/rules/{ruleId:guid}",
        "tenants/{tenantId}/rules/{RuleId}",
    };

    [Theory(DisplayName = "[SEC][UC-005] a permission-denial audit that names its entity id parameter is accepted when "
                          + "the route writes that token constrained or in another case, once, and no APILITE018")]
    [MemberData(nameof(EntityRoutes))]
    public void An_entity_id_token_is_read_with_the_same_reader(string route)
    {
        var declaration = "[ApiController(\"" + route + "\")] public class C { [Delete(\"\")] "
            + "[RequirePermission(\"things.manage\")] "
            + "[AuditPermissionDenial(\"rule\", \"delete\", EntityIdRouteParameter = \"ruleId\")] "
            + "public Task<IResult> Remove([CurrentUser] Guid userId, Guid tenantId, Guid ruleId) => " + Ok + "; }";

        var run = Run("SecEntityId", declaration);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("Guid.Empty", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-005] an entity id named twice in the route (also in another case) is still refused "
                        + "as APILITE018, so the count is of tokens read the same way")]
    public void An_entity_id_token_written_twice_is_refused()
    {
        var declaration = "[ApiController(\"tenants/{tenantId}/rules/{ruleId}/{RULEID}\")] public class C { "
            + "[Delete(\"\")] [RequirePermission(\"things.manage\")] "
            + "[AuditPermissionDenial(\"rule\", \"delete\", EntityIdRouteParameter = \"ruleId\")] "
            + "public Task<IResult> Remove([CurrentUser] Guid userId, Guid tenantId, Guid ruleId) => " + Ok + "; }";

        var run = Run("SecEntityIdTwice", declaration);

        Assert.Single(run.Diagnostics, d => d.Id == "APILITE018");
    }

    private static string Controller(string route, string gate, string parameter) =>
        "[ApiController(\"" + route + "\")] public class C { [Get(\"\")] " + gate
        + "public Task<IResult> List(Guid " + parameter + ") => " + Ok + "; }";

    private static string Plain(string route, string gate) =>
        "[ApiController(\"" + route + "\")] public class C { [Get(\"\")] " + gate
        + "public Task<IResult> List(string a, string tenantId) => " + Ok + "; }";

    private static GeneratorCompileHarness.Outcome Run(string name, string declaration) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Usings + declaration, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator());
}
