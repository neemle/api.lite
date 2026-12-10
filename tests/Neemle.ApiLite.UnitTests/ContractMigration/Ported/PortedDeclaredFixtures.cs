using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-198: the declared fixtures the ported rows need beyond the ones of McpSecurityHarness. They are composed from its
// public members (DeclaredStandard, DeclaredVariant, Compile) and edit nothing of it.
internal static class PortedDeclaredFixtures
{
    // The declared models of the harness with the facts of a request declared: the generated tool stamps the tenant and
    // the scope its models found on RequestFacts before it asks the admission stage.
    internal static string WithFacts(string declaredSource)
    {
        const string audit = "[assembly: ApiLiteDenialAudit(";
        var at = declaredSource.IndexOf(audit, StringComparison.Ordinal);
        Assert.True(at > 0, "the declared models of the harness changed shape");
        return declaredSource.Insert(at, "[assembly: ApiLiteFacts(typeof(Neemle.ApiLite.RequestFacts))]\n");
    }

    private static readonly Lazy<McpSecurityHarness.Built> Facts = new(() =>
        McpSecurityHarness.Compile(WithFacts(McpSecurityHarness.DeclaredStandard), loaded: true));

    // Every tool of DeclaredStandard, facts declared.
    internal static McpSecurityHarness.Built DeclaredFactsFixture => Facts.Value;

    // Tools no shared fixture has: two optional tenants, and an optional scope, on a private class.
    internal const string OptionalTools = """
        [Authorize]
        public class OptionalTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantA", AbsentReason = "lists across tenants")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantB", AbsentReason = "lists across tenants")]
            [McpTool("opt.tenants", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Tenants(Guid? tenantA, Guid? tenantB) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId", AbsentReason = "lists across scopes")]
            [McpTool("opt.scope", Description = "d", Mask = "m",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> OnlyScope(Guid? scopeId) => Act.Run();
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Optionals = new(() =>
        McpSecurityHarness.Compile(WithFacts(McpSecurityHarness.DeclaredVariant(OptionalTools)), loaded: true));

    internal static McpSecurityHarness.Built OptionalFactsFixture => Optionals.Value;

    // The generators of a controller fixture: the MCP tools, the registration, the endpoints and the OpenAPI document.
    internal static GeneratorCompileHarness.Outcome RunAll(string source, string name)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name + Guid.NewGuid().ToString("N"), source, references, uniqueName: false),
            new McpToolGenerator(), new RegistrationGenerator(), new ApiGenerator(), new OpenApiGenerator());
    }

    // The same, emitted and loaded, for a fixture that carries an [ApiController] class (the registration refers to the
    // generated OpenApi type, so the shared Compile cannot load it).
    internal static McpSecurityHarness.Built LoadAll(string source, string name)
    {
        var run = RunAll(source, name);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        return new McpSecurityHarness.Built(
            assembly, registration, run.Text("ApiLite.McpTools.g.cs"), "", [.. run.Diagnostics]);
    }
}
