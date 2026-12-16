using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclarationRegistrationTests
{
    private const string BrokenModel = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(GateAccess), Reach = "Missing")]

        """;

    private const string Controller = "[Authorize] [Get(\"x/{orgId}\")] public Task A() => Task.CompletedTask;";

    [Fact(DisplayName = "the shipped generator reports a declaration that does not check, at the attribute that "
                        + "declares it")]
    public void The_shipped_generator_reports_a_bad_declaration()
    {
        var run = GateHost.Run(Controller, "", BrokenModel);

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE056");
        var span = reported.Location.GetLineSpan();
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Equal("Declarations.cs", span.Path);
        Assert.Equal(4, span.StartLinePosition.Line);
        Assert.Contains("method 'Missing' is not declared on 'GateAccess'", reported.GetMessage());
    }

    [Fact(DisplayName = "a declaration that was dropped leaves the host a host that declared something: the route "
                        + "names no declared token, so nothing is read from the earlier runtime types")]
    public void A_dropped_model_is_not_replaced_by_the_runtime_types()
    {
        var run = GateHost.Run(
            "[Authorize] [Get(\"x/{tenantId}\")] public Task<IResult> A(Guid tenantId) => null!;", "",
            "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(GateAccess), Reach = \"Missing\")]\n");

        var text = run.Text("ApiLite.Endpoints.g.cs");
        Assert.Single(run.Diagnostics, d => d.Id == "APILITE056");
        Assert.DoesNotContain("CanAccessTenant", text);
        Assert.Contains("var __rv_tenantId = global::System.Guid.TryParse(ctx.Request.RouteValues[\"tenantId\"]", text);
    }

    [Fact(DisplayName = "the generators call DeclarationDiagnostics.Register exactly once, in ApiGenerator")]
    public void Register_is_called_once_in_the_shipped_pipeline()
    {
        var folder = Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "ApiGenerator.cs"))!;
        var callers = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("DeclarationDiagnostics.Register(", StringComparison.Ordinal))
            .Select(Path.GetFileName).ToList();

        Assert.Equal(["ApiGenerator.cs"], callers);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            File.ReadAllText(Path.Combine(folder, "ApiGenerator.cs")), @"DeclarationDiagnostics\.Register\("));
    }
}
