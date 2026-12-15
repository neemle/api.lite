using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UndeclaredLibraryModelTests
{
    private const string Id = "APILITE064";

    private const string Ret = "Task Run(Guid tenantId) => Task.CompletedTask;";

    private const string Api = "[ApiController(\"a\")] public class Api { [Authorize] [Get(\"{tenantId}/x\")] public "
        + Ret + " }";

    private const string Declares = """
        [assembly: Neemle.ApiLite.Declarations.ApiLiteModel("TENANTID", typeof(System.Guid), typeof(object))]

        """;

    private static Diagnostic[] Undeclared(Compilation compilation, BuildProperties? properties = null)
    {
        var run = GeneratorCompileHarness.Run(
            (Microsoft.CodeAnalysis.CSharp.CSharpCompilation)compilation, properties ?? BuildProperties.None,
            new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        return [.. run.Diagnostics.Where(d => d.Id == Id)];
    }

    private static Diagnostic[] Hosted(string types, string head = "") =>
        Undeclared(Compile(Source(""), Image(Library(types, head))));

    private static string Never(string action, string route, string token, string signing = "") =>
        $"{action} (assembly Lib): route '{route}' names '{token}', a model this project declares, but assembly Lib "
        + "generates the endpoint without it, so its caller is never asked about that model; declare the model in Lib "
        + "with [assembly: ApiLiteModel]" + signing + ", or remove the reference to Lib";

    private const string Sign = " and add [Authorize] to the action there";

    private const string One = "; a route is asked about one model, so declare only the one this route is about and "
        + "rename the others in Lib";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE064 refuses a referenced action whose route names a model that only "
        + "this project declares")]
    [InlineData(Api, "Api.Run", "/api/v1/a/{tenantId}/x", "tenantId")]
    [InlineData("[ApiController(\"a\")] public class Api { [Get(\"{TenantId}/x\")] public " + Ret + " }", "Api.Run",
        "/api/v1/a/{TenantId}/x", "TenantId")]
    [InlineData("public class Outer { " + Api + " }", "Outer.Api.Run", "/api/v1/a/{tenantId}/x", "tenantId")]
    public void A_library_route_of_an_undeclared_model_is_refused(
        string types, string action, string route, string token)
    {
        var diagnostic = Assert.Single(Hosted(types));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        var signing = types.Contains("[Authorize]", StringComparison.Ordinal) ? "" : Sign;
        Assert.Equal(Never(action, route, token, signing), Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE064 reports each model token of a referenced route")]
    public void Each_token_of_a_route_is_reported()
    {
        var reported = Hosted("[ApiController(\"a\")] public class Api { [Get(\"{tenantId}/{scopeId}/{x}\")] public "
            + "Task Run(Guid tenantId, Guid scopeId, Guid x) => Task.CompletedTask; }");

        Assert.Equal(
            [
                Never("Api.Run", "/api/v1/a/{tenantId}/{scopeId}/{x}", "scopeId", Sign) + One,
                Never("Api.Run", "/api/v1/a/{tenantId}/{scopeId}/{x}", "tenantId", Sign) + One,
            ],
            reported.Select(Message).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[APIL-199] APILITE064 is quiet where the library declares the model, skips resource gates "
        + "or names no declared model")]
    [InlineData(Api, Declares)]
    [InlineData("[ApiController(\"a\", SkipResourceGates = true)] public class Api { [Authorize] "
        + "[Get(\"{tenantId}/x\")] public " + Ret + " }", "")]
    [InlineData("[ApiController(\"a\")] public class Api { [Authorize] [Get(\"{otherId}/x\")] public "
        + "Task Run(Guid otherId) => Task.CompletedTask; }", "")]
    public void A_route_that_is_asked_or_names_no_model_is_not_reported(string types, string head) =>
        Assert.Empty(Hosted(types, head));

    [Fact(DisplayName = "[APIL-199] APILITE064 is quiet for the project's own route, for a project with no model and "
        + "under the pre-compile stand-down")]
    public void Own_routes_model_less_projects_and_stood_down_builds_report_nothing()
    {
        var library = Image(Library(Api));
        var modelLess = Compile(ModelRestHosts.Usings, library);
        var stoodDown = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLitePreCompile"] = "true" });

        Assert.Empty(Undeclared(Compile(Source(Api.Replace("class Api", "class Own", StringComparison.Ordinal)))));
        Assert.Empty(Undeclared(modelLess));
        Assert.Single(Undeclared(Compile(Source(""), library)));
        Assert.Empty(Undeclared(Compile(Source(""), library), stoodDown));
    }
}
