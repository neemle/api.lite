using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-137: the declared denial audit is passed a default for a model a refusal does not name. MmAudit takes the text
// model orgId as a non-nullable string: the generated files are nullable-enabled, so a bare default there warns CS8625
// and fails a build that treats warnings as errors.
[Trait("Layer", "Unit")]
public sealed class AuditTextModelNullabilityTests
{
    private const string Classes = """
        [Authorize]
        public class TextTools
        {
            [RequirePermission("p")]
            [AuditPermissionDenial("item", "write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("text.audit", Description = "d", Mask = "Masked", View = typeof(ThingView),
                Serialized = typeof(MmJson))]
            public Task<Outcome<Thing>> Audited(Guid tenantId) => Act.Run();
        }

        [ApiController("text")]
        public sealed class TextController
        {
            [Authorize]
            [RequirePermission("p")]
            [AuditPermissionDenial("item", "write")]
            [Get("{tenantId}")]
            public Task<IResult> Read(Guid tenantId) => null!;
        }
        """;

    [Fact(DisplayName = "[UC-029] [APIL-137] a denial audit that takes a text model token compiles without CS8625 on "
                        + "REST, on an MCP tool and on the refusals the library decides")]
    public void The_generated_default_of_a_text_id_is_null_forgiven()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "TextAudit", ModelMcpRun.Source(Classes, ModelMcpHosts.Models, ModelMcpHosts.Types), references),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator());
        var diagnostics = run.Output.GetDiagnostics();

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8625");
        Assert.All(
            new[] { "ApiLite.Endpoints.g.cs", "ApiLite.McpTools.g.cs", RegistrationGenerator.McpHint },
            file => Assert.Contains("default!", run.Text(file), StringComparison.Ordinal));
    }
}
