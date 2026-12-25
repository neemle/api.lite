using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class ModelRestRun
{
    internal static CSharpCompilation Compile(string members, string declarations, string types, string attributes = "")
    {
        var controller = "[ApiController" + attributes + "]\npublic sealed class C\n{\n    public C() { }\n" + members + "\n}\n";
        var trees = new[]
        {
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + declarations, null, "Declarations.cs"),
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + types, null, "Types.cs"),
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + controller, null, "Controller.cs"),
        };
        return GeneratorCompileHarness.Compile(
            "Hosted" + Guid.NewGuid().ToString("N"), trees, GeneratorCompileHarness.PlatformReferences());
    }

    internal static GeneratorCompileHarness.Outcome Run(
        string members, string declarations, string types, string attributes = "",
        params IIncrementalGenerator[] generators) =>
        GeneratorCompileHarness.Run(
            Compile(members, declarations, types, attributes),
            generators.Length == 0 ? [new ApiGenerator()] : generators);

    internal static GeneratorCompileHarness.Outcome Errorless(GeneratorCompileHarness.Outcome run)
    {
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return run;
    }

    internal static string Endpoints(string members, string declarations, string types, string attributes = "")
    {
        var run = Errorless(Run(members, declarations, types, attributes));
        return run.Text("ApiLite.Endpoints.g.cs");
    }

    internal static string Registration(string members, string declarations, string types)
    {
        var run = GeneratorCompileHarness.Run(
            Compile(members, declarations, types), new ApiGenerator(), new RegistrationGenerator());
        return run.Text("ApiLite.Registration.g.cs");
    }

    internal static string Action(string endpoints, string route)
    {
        var start = endpoints.IndexOf("\"" + route + "\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no emitted action for route " + route);
        var next = endpoints.IndexOf("app.Map", start, StringComparison.Ordinal);
        return next < 0 ? endpoints[start..] : endpoints[start..next];
    }

    internal static string[] Ids(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal)];
}
