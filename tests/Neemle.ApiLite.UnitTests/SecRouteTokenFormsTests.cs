using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, authorization escalation by construction: the tenant and scope hooks, and the APILITE040 refusal of a
// route that authenticates nobody, depend on reading the route token. ASP.NET Core binds {tenantId:guid}, {tenantId?},
// {*tenantId} and {**tenantId} as the same route value as {tenantId}, so each form must be read as a token: a form the
// reader missed would run with no hook and no refusal. [Authorize] on a base class is not inherited, on REST as here.
[Trait("Layer", "Unit")]
public sealed class SecRouteTokenFormsTests
{
    private const string Usings = "using System; using System.Threading.Tasks; using Microsoft.AspNetCore.Http; "
        + "using Neemle.ApiLite;\n";

    private const string Ok = "Task.FromResult(Results.Ok())";

    private static readonly string[] Forms =
        ["{0}", "{0}:guid", "{0}?", "*{0}", "**{0}", "{0}:guid?"];

    public static TheoryData<string, string, string> TokenForms()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var form in Forms)
        {
            data.Add("tenants/{" + string.Format(form, "tenantId") + "}/things", "tenantId", "CanAccessTenant");
            data.Add("scopes/{" + string.Format(form, "scopeId") + "}/items", "scopeId", "CanAccessScope");
        }

        return data;
    }

    [Theory(DisplayName = "[SEC][UC-005] a tenant or scope token written constrained, optional, catch-all or "
                          + "defaulted is still a token: a route that authenticates nobody is the APILITE040 error")]
    [MemberData(nameof(TokenForms))]
    public void Every_token_form_on_an_open_route_is_a_build_error(string route, string token, string hook)
    {
        var declaration = "[ApiController(\"" + route + "\")] public class C { [Get(\"\")] "
            + "public Task<IResult> List(Guid " + token + ") => " + Ok + "; }";

        var run = Run("SecFormOpen", declaration);

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE040");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.NotEmpty(hook);
    }

    [Theory(DisplayName = "[SEC][UC-005] the same forms with [Authorize] compile and the generated endpoint runs the "
                          + "tenant or scope hook, so the error above is the missing gate and the forms are read")]
    [MemberData(nameof(TokenForms))]
    public void Every_token_form_on_a_gated_route_runs_the_hook(string route, string token, string hook)
    {
        var declaration = "[ApiController(\"" + route + "\")] public class C { [Get(\"\")] [Authorize] "
            + "public Task<IResult> List(Guid " + token + ") => " + Ok + "; }";

        var run = Run("SecFormGated", declaration);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(hook, run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private const string Base = "[Authorize] public abstract class AuthorizedBase { } ";

    [Fact(DisplayName = "[SEC][UC-005] [Authorize] on a base class is NOT inherited: a derived controller's tenant "
                        + "route that does not declare its own gate is the APILITE040 error")]
    public void A_base_class_authorize_does_not_gate_a_derived_tenant_route()
    {
        var declaration = Base + "[ApiController(\"tenants/{tenantId}/things\")] public class C : AuthorizedBase { "
            + "[Get(\"\")] public Task<IResult> List(Guid tenantId) => " + Ok + "; }";

        var run = Run("SecBaseOpen", declaration);

        Assert.Single(run.Diagnostics, d => d.Id == "APILITE040");
    }

    [Fact(DisplayName = "[SEC][UC-005] a derived controller that declares its own [Authorize] on the class compiles, "
                        + "and a base-class [Authorize] makes no endpoint authenticate (fail closed for the build)")]
    public void Only_the_controllers_own_authorize_counts()
    {
        var own = Base + "[ApiController(\"tenants/{tenantId}/things\")] [Authorize] public class C : AuthorizedBase { "
            + "[Get(\"\")] public Task<IResult> List(Guid tenantId) => " + Ok + "; }";
        var inherited = Base + "[ApiController(\"things\")] public class D : AuthorizedBase { "
            + "[Get(\"\")] public Task<IResult> List() => " + Ok + "; }";

        var gated = Run("SecBaseOwn", own);
        var plain = Run("SecBasePlain", inherited);

        Assert.DoesNotContain(gated.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("IAuthenticator", gated.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("IAuthenticator", plain.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private static GeneratorCompileHarness.Outcome Run(string name, string declaration) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                name, Usings + TenantDeclarations.Access + declaration, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator());
}
