using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

internal static class AccessRows
{
    internal const string Ret = "Task Run() => Task.CompletedTask;";

    internal const string ById = "Task Run(Guid tenantId) => Task.CompletedTask;";

    internal const string Controller = "[ApiController(\"a\")] ";

    internal const string Route = "[Authorize] [Get(\"{tenantId}/x\")] ";

    internal const string Tool = "[McpTool(\"g.t\")] ";

    internal static string DeclareHere(string assembly) =>
        $"assembly {assembly} declares it with [assembly: ApiLiteGate] but this project, which generates the call, "
        + "does not; declare the model and the gate here";

    internal static string NoneOfItsOwn(string kind) =>
        $"the served method carries no {kind} of its own; put one on it, or remove this one";

    internal const string Public =
        "; or, if this method is meant to be public, declare it with 'new' instead of 'override'";

    internal static MetadataReference Named(string assembly, string source, params MetadataReference[] also)
    {
        var library = GeneratorCompileHarness.Compile(
            assembly, [GeneratorCompileHarness.Parse(ModelRestHosts.Usings + source)], [.. References, .. also]);
        Assert.Empty(library.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return Image(library);
    }

    internal static CSharpCompilation Plain(string source, params MetadataReference[] also) =>
        Compile(ModelRestHosts.Usings + source, also);

    internal static string[] Messages(CSharpCompilation compilation, string id)
    {
        var run = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        return
        [
            .. run.Diagnostics.Where(d => d.Id == id).Select(d => d.GetMessage(CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal),
        ];
    }

    internal static string Gate(string carrier, string gate, string why) =>
        SweptAccessTests.Never(carrier, gate, why);
}
