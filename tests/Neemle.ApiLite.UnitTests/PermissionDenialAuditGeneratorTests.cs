using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class PermissionDenialAuditGeneratorTests
{
    [Fact]
    public void Valid_declarations_emit_one_awaited_audit_before_the_shared_forbidden_result()
    {
        var run = Generate(ValidSource);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var denied = Slice(run.Generated, "HasPermissionAsync", "var __c = new");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(denied, "Record\\("));
        Assert.Contains("__tenantId", denied);
        Assert.Contains("Guid.Parse(__uid)", denied);
        Assert.Contains("\"automation_rule\"", denied);
        Assert.Contains("__ea_ruleId", denied);
        var parsed = run.Generated.IndexOf("var __ev_ruleId = global::System.Guid.TryParse(", StringComparison.Ordinal);
        Assert.True(parsed >= 0 && parsed < run.Generated.IndexOf("HasPermissionAsync", StringComparison.Ordinal));
        Assert.Contains("RouteValues[\"ruleId\"]", run.Generated);
        Assert.Contains("\"delete\"", denied);
        Assert.Contains(
            "await ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.IPermissionDenialAudit>().Record(",
            denied, StringComparison.Ordinal);
        Assert.True(denied.IndexOf("await ctx.RequestServices", StringComparison.Ordinal)
                    < denied.IndexOf("ApiHelpers.Forbidden()", StringComparison.Ordinal));
        Assert.DoesNotContain("catch", denied, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[RequirePermission(\"harness.manage\")]", "", "requires [RequirePermission]")]
    [InlineData("[ApiController(\"tenants/{tenantId}\")]", "[ApiController(\"tenants/{tenantId}\", SkipResourceGates = true)]", "declared model route token")]
    [InlineData("[AuditPermissionDenial(\"automation_rule\", \"delete\", EntityIdRouteParameter = \"ruleId\")]", "[AuditPermissionDenial(\"automation_rule\", \"delete\", EntityIdRouteParameter = \"ruleId\")]\n            [AuditPermissionDenial(\"automation_rule\", \"delete\")]", "exactly one")]
    [InlineData("[AuditPermissionDenial(\"automation_rule\", \"delete\", EntityIdRouteParameter = \"ruleId\")]", "[AuditPermissionDenial(\"\", \"delete\", EntityIdRouteParameter = \"ruleId\")]", "non-blank")]
    [InlineData("EntityIdRouteParameter = \"ruleId\"", "EntityIdRouteParameter = \"missing\"", "exactly one Guid")]
    [InlineData("Guid ruleId", "string ruleId", "exactly one Guid")]
    [InlineData("automation-rules/{ruleId}", "automation-rules/{ruleId}/{ruleId}", "exactly one Guid")]
    public void Invalid_declarations_fail_closed_with_APILITE018(string oldText, string newText, string expected)
    {
        var run = Generate(ValidSource.Replace(oldText, newText, StringComparison.Ordinal));
        var diagnostic = Assert.Single(run.Diagnostics, d => d.Id == "APILITE018");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains(expected, diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("\"automation_rule\", \"delete\"", "\"automation_rule\", \"\"",
        "entityType and attempted must be non-blank compile-time strings")]
    [InlineData("EntityIdRouteParameter = \"ruleId\"", "EntityIdRouteParameter = \"\"",
        "EntityIdRouteParameter must be omitted or name one Guid route parameter")]
    public void Blank_metadata_values_fail_closed_with_the_exact_APILITE018_diagnostic(
        string oldText, string newText, string reason)
    {
        var run = Generate(ValidSource.Replace(oldText, newText, StringComparison.Ordinal));
        var diagnostic = Assert.Single(run.Diagnostics, d => d.Id == "APILITE018");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(
            "Action 'Delete' (route '/api/v1/tenants/{tenantId}/automation-rules/{ruleId}') carries an "
            + "invalid permission-denial audit "
            + $"declaration: {reason}. The audit is part of the generated permission-denial branch, so an "
            + "ambiguous or provenance-free declaration is refused instead of compiling without the promised audit.",
            diagnostic.GetMessage());
    }

    [Fact]
    public void Omitted_entity_id_emits_Guid_empty()
    {
        var source = ValidSource
            .Replace(", EntityIdRouteParameter = \"ruleId\"", "", StringComparison.Ordinal)
            .Replace("/{ruleId}", "", StringComparison.Ordinal)
            .Replace(", Guid ruleId", "", StringComparison.Ordinal);
        var run = Generate(source);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("global::System.Guid.Empty", run.Generated);
    }

    private static (Diagnostic[] Diagnostics, string Generated) Generate(string source)
    {
        return GeneratorCompileHarness.Generate(
            GeneratorCompileHarness.Compile(
                "FxGenerator",
                source.Replace(
                    "namespace FxGeneratorHarness;",
                    TenantDeclarations.Access + TenantDeclarations.DenialAudit + "namespace FxGeneratorHarness;",
                    StringComparison.Ordinal),
                References, nullable: false),
            "ApiLite.Endpoints.g.cs",
            new ApiGenerator());
    }

    private static string Slice(string source, string startToken, string endToken)
    {
        var start = source.IndexOf(startToken, StringComparison.Ordinal);
        var end = source.IndexOf(endToken, start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, source);
        return source[start..end];
    }

    private static readonly MetadataReference[] References = GeneratorCompileHarness.PlatformReferencesWith(
    [
        typeof(Neemle.ApiLite.ApiControllerAttribute).Assembly.Location,
        typeof(IResult).Assembly.Location,
        typeof(Results).Assembly.Location,
    ]);

    private const string ValidSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace FxGeneratorHarness;

        [ApiController("tenants/{tenantId}")]
        public sealed class Controller
        {
            [Delete("automation-rules/{ruleId}")]
            [RequirePermission("harness.manage")]
            [AuditPermissionDenial("automation_rule", "delete", EntityIdRouteParameter = "ruleId")]
            public Task<IResult> Delete([CurrentUser] Guid userId, Guid tenantId, Guid ruleId) =>
                Task.FromResult(Results.Ok());
        }
        """;
}
