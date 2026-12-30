using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapInjectionPointTests
{
    private const string ContainerName = "attributes";

    private static string Probe(bool markOnTheRequestBody) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace InjectionPointProbe;

        public sealed class WriteBody
        {
            {{(markOnTheRequestBody ? "[McpConfiguredMap]" : "")}}
            public System.Collections.Generic.IReadOnlyDictionary<string, object?> {{char.ToUpperInvariant(ContainerName[0]) + ContainerName[1..]}} { get; init; }
                = new System.Collections.Generic.Dictionary<string, object?>();
        }

        public sealed class ReadBody
        {
            {{(markOnTheRequestBody ? "" : "[McpConfiguredMap]")}}
            public System.Collections.Generic.IReadOnlyDictionary<string, object?> {{char.ToUpperInvariant(ContainerName[0]) + ContainerName[1..]}} { get; init; }
                = new System.Collections.Generic.Dictionary<string, object?>();
        }

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            [Put("things")]
            public System.Threading.Tasks.Task<IResult> Write(WriteBody body) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok(new ReadBody()));
        }
        """;

    private static string ConfiguredMap(string source)
    {
        CSharpGeneratorDriver.Create(new OpenApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(source), out var output, out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var tree = output.SyntaxTrees.SingleOrDefault(
            t => t.FilePath.EndsWith("ApiLite.OpenApi.g.cs", StringComparison.Ordinal));
        Assert.True(tree is not null, "the generator emitted no OpenAPI fragment file");

        var model = output.GetSemanticModel(tree!);
        var declarator = tree!.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Single(v => v.Identifier.ValueText == "ConfiguredMaps");
        var symbol = (IFieldSymbol)model.GetDeclaredSymbol(declarator)!;
        Assert.True(symbol.HasConstantValue, "ConfiguredMap is not a compile-time constant");
        return (string)symbol.ConstantValue!;
    }

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compiles(
        CSharpCompilation.Create(
            "InjectionPointProbe",
            [CSharpSyntaxTree.ParseText(source)],
            EndpointRuntimeHarness.References(),
            new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)));

    [Fact(DisplayName = "a scope-shaped marker on a REST request body makes the generator emit an injection point")]
    public void A_marked_request_body_produces_an_injection_point()
    {
        var wired = ConfiguredMap(Probe(markOnTheRequestBody: true));
        Assert.NotEqual("", wired);
        Assert.Contains("\"container\":\"" + ContainerName + "\"", wired, StringComparison.Ordinal);
        Assert.Contains("\"schema\":\"WriteBody\"", wired, StringComparison.Ordinal);
        Assert.Contains("/components/schemas/WriteBody/properties/" + ContainerName, wired, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the same corpus with the marker on a type that is not a request body emits no injection point")]
    public void A_marker_off_the_request_body_produces_nothing()
    {
        var unwired = ConfiguredMap(Probe(markOnTheRequestBody: false));
        Assert.Equal("", unwired);
    }
}
