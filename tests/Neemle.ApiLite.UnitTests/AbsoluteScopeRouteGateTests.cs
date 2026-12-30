using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class AbsoluteScopeRouteGateTests
{
    private const string GateCall = "__scopeIdAccess.CanAccessScope(";
    private const string Construction = "new global::AbsoluteRouteProbe.ProbeController()";

    [Fact(DisplayName = "a ROOT-LEVEL absolute route carrying {scopeId} still emits the generated CanAccessScope "
        + "gate, and it stands ahead of every statement that could read a row for that scope")]
    public void The_root_level_scope_route_is_gated_by_the_generated_hook()
    {
        var gated = Endpoints("""
            [Get("/scopes/{scopeId}/openapi.json")]
            public System.Threading.Tasks.Task<IResult> Document([CurrentUser] Guid userId, Guid scopeId) =>
                System.Threading.Tasks.Task.FromResult(Results.Text("PROBE-HANDLER-BODY", "application/json"));
            """);

        var gate = gated.IndexOf(GateCall, StringComparison.Ordinal);
        var controller = gated.IndexOf(Construction, StringComparison.Ordinal);

        Assert.Contains("\"/scopes/{scopeId}/openapi.json\"", gated, StringComparison.Ordinal);
        Assert.True(gate >= 0, "the emitted endpoint for a root-level {scopeId} route carries no "
            + "CanAccessScope gate, so this route would answer a scope's data to anyone who asked:\n" + gated);
        Assert.True(controller > gate,
            "the controller is CONSTRUCTED before the gate runs, so the handler could read a row for a "
            + "scope the caller may not see:\n" + gated);
    }

    [Fact(DisplayName = "the same absolute route WITHOUT a {scopeId} token emits no CanAccessScope at all, so the "
        + "assertion above is reading this route's own gate rather than something the template emits regardless")]
    public void The_control_route_emits_no_scope_gate()
    {
        var ungated = Endpoints("""
            [Get("/openapi.json")]
            public System.Threading.Tasks.Task<IResult> Document([CurrentUser] Guid userId) =>
                System.Threading.Tasks.Task.FromResult(Results.Text("{}", "application/json"));
            """);

        Assert.Contains(Construction, ungated, StringComparison.Ordinal);
        Assert.DoesNotContain(GateCall, ungated, StringComparison.Ordinal);
    }

    private static readonly Type[] Anchors =
    [
        typeof(Microsoft.AspNetCore.Http.IResult), typeof(Microsoft.AspNetCore.Http.Results),
        typeof(Microsoft.AspNetCore.Routing.RouteData), typeof(Neemle.ApiLite.ApiHelpers),
        typeof(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions),
    ];

    private static string Endpoints(string action)
    {
        Assert.NotEmpty(Anchors);
        var source = $$"""
            using System;
            using System.Collections.Generic;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace AbsoluteRouteProbe;

            [ApiController]
            public class ProbeController
            {
                {{action}}
            }
            """;

        var compilation = GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
            "AbsoluteRouteProbe_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(
                source.Replace(
                    "namespace AbsoluteRouteProbe;", TenantDeclarations.Access + "namespace AbsoluteRouteProbe;",
                    StringComparison.Ordinal),
                new CSharpParseOptions(LanguageVersion.Latest))],
            GeneratorCompileHarness.LoadedAssemblyReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()));

        return string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal))
            .Select(t => t.ToString()));
    }
}
