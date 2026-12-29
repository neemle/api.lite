using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA): a tools library with no [McpToolHost] and a peer generator that supplies a constant named in
// an [ApiParam] and adds a member to a tool's body. It says what the FINAL compilation and the analyzer see.
public sealed class QaPeerProofTests
{
    private sealed class Peer : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) => spc.AddSource("Peer.g.cs",
                """
                namespace Wire
                {
                    public static class PeerTexts { public const string A = "a"; }
                    public sealed partial record Pick { public string? Secret { get; set; } }
                }
                """));
    }

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            public sealed record Row(int A);

            public sealed partial record Pick(string Name, int? Size);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<Row>> Make(Pick pick, /*kind*/ string kind) => throw new NotImplementedException();
            }
        }
        """;

    [Fact]
    public async Task Say()
    {
        foreach (var (label, attribute) in new[]
                 {
                     ("peer-constant", "[ApiParam(\"x\", Values = new[] { PeerTexts.A })]"),
                     ("literal-control", "[ApiParam(\"x\", Values = new[] { \"a\" })]"),
                 })
        {
            var compilation = GeneratorCompileHarness.Compile(
                "PeerProof", Source.Replace("/*kind*/", attribute, StringComparison.Ordinal), McpGoldenReferences.All(),
                uniqueName: false);
            var driver = GeneratorCompileHarness.NewDriver(
                    BuildProperties.None, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
                    new SeenMembersGenerator(), new ApiGenerator(), new Peer())
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var told);
            var errors = output.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
            var analysed = await output
                .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new PeerAddedMemberAnalyzer()))
                .GetAnalyzerDiagnosticsAsync();
            var manifest = driver.GetRunResult().GeneratedTrees.Any(t => t.FilePath.EndsWith(
                "ApiLite.SeenMembers.g.cs", StringComparison.Ordinal));

            Console.WriteLine($"QAPEER {label} finalCompileErrors={errors.Length} manifest={manifest} "
                + $"generatorDiagnostics=[{string.Join(",", told.Select(x => x.Id + ":" + x.Severity))}] "
                + $"analyzer=[{string.Join(",", analysed.Select(x => x.Id + ":" + x.Severity))}]");
            foreach (var diagnostic in told.Concat(analysed)) Console.WriteLine("QAPEER   " + diagnostic);
            foreach (var error in errors) Console.WriteLine("QAPEER   " + error);
        }
    }
}
