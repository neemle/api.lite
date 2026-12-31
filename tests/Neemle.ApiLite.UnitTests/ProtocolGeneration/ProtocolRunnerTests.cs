using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Runner;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-236 AC5: the protocol generator under the pre-compile runner.
[Trait("Layer", "Unit")]
public sealed class ProtocolRunnerTests : IDisposable
{
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "apilite-protocols-" + Guid.NewGuid().ToString("N"));

    public ProtocolRunnerTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private string Out => Path.Combine(root, "out");

    private string Write(string name, string text)
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, text);
        return path;
    }

    // The runner as the build runs it, with the generators it ships.
    private (int Exit, string Text, string Source) Execute(string source, params string[] options)
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var file = Write("Shop.cs", source);
        var sources = Write("sources.txt", file + "\n" + Write("Markers.cs", Markers) + "\n");
        var references = Write("refs.txt", string.Join("\n", platform));
        var output = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(
            [Out, sources, references, .. options], Neemle.ApiLite.Runner.Runner.DefaultGenerators(), output);
        return (exit, output.ToString(), file);
    }

    [Fact(DisplayName = "[APIL-236 AC5] the runner reports a refused marker as the compiler does, and writes nothing")]
    public void A_refusal_appears_through_the_runner()
    {
        var (exit, text, file) = Execute(Unverbed);

        var compiled = Assert.Single(Run(Compile(Unverbed)).Diagnostics);
        var at = compiled.Location.GetLineSpan().StartLinePosition;
        Assert.Equal(1, exit);
        Assert.Contains($"{file}({at.Line + 1},{at.Character + 1}): error APILITE069: {compiled.GetMessage()}", text);
        Assert.False(Directory.Exists(Out));
    }

    [Fact(DisplayName = "[APIL-236 AC3, AC5] the runner reports ApiLiteJson=stj with a marker")]
    public void Stj_appears_through_the_runner()
    {
        var (exit, text, _) = Execute(
            Orders("[Soap] [Get(\"one\")] public Task Read() => Task.CompletedTask;"), "ApiLiteJson=stj");

        Assert.Equal(1, exit);
        Assert.Contains("error APILITE069: Shop.OrdersController.Read cannot be carried by SOAP: " + Stj, text);
    }

    private static readonly string Unmarked = Orders("[Get(\"one\")] public Task Read() => Task.CompletedTask;");

    // A run in which the protocol generator wrote nothing, reported as if it had read the given compilation: the state
    // of a marked build the generator has nothing for, which stays reachable whatever it comes to write.
    private (int Exit, string Text) Finish(
        CSharpCompilation read, IReadOnlyList<SyntaxTree> sources, params ISourceGenerator[] generators)
    {
        var run = new ApiPass(Out, generators, CSharpParseOptions.Default, new Dictionary<string, string>())
            .Run(Compile(Unmarked));
        var output = new StringWriter();
        return (RunReport.Finish(run with { Read = read }, sources, Out, output), output.ToString());
    }

    private (int Exit, string Text) Finish(string declared, params ISourceGenerator[] generators)
    {
        var read = Compile(declared);
        return Finish(read, [.. read.SyntaxTrees], generators);
    }

    [Theory(DisplayName = "[APIL-236 AC5] a marked action and no file of the protocol generator is PRECOMPILE002")]
    [InlineData("Grpc")]
    [InlineData("Soap")]
    public void Silence_on_a_marked_source_fails(string marker)
    {
        var (exit, text) = Finish(
            Orders($"[{marker}] [Get(\"one\")] public Task Read() => Task.CompletedTask;"),
            new ProtocolGenerator().AsSourceGenerator());

        Assert.Equal(1, exit);
        Assert.Contains(
            "error PRECOMPILE002: generator Neemle.ApiLite.Generator.ProtocolGenerator emitted no file although the "
            + "sources declare a [Grpc] or [Soap] method; this package version writes no file for that protocol yet",
            text);
        Assert.False(Directory.Exists(Out));
    }

    [Fact(DisplayName = "[APIL-236 AC5] a marker bound by another generator's file, not by the sources alone, counts")]
    public void A_marker_another_file_binds_counts()
    {
        SyntaxTree[] sources =
        [
            GeneratorCompileHarness.Parse(Markers),
            GeneratorCompileHarness.Parse(Orders("[Rpc] [Get(\"one\")] public Task Read() => Task.CompletedTask;")),
        ];
        var alias = GeneratorCompileHarness.Parse("global using Rpc = Neemle.ApiLite.GrpcAttribute;");
        var read = GeneratorCompileHarness.Compile(
            "PeerAlias", [.. sources, alias], GeneratorCompileHarness.ShippedReferences());

        var (exit, text) = Finish(read, sources, new ProtocolGenerator().AsSourceGenerator());

        Assert.Equal(1, exit);
        Assert.Contains("PRECOMPILE002: generator Neemle.ApiLite.Generator.ProtocolGenerator", text);
    }

    [Fact(DisplayName = "[APIL-236 AC5] the shipped runner fails a marked build exactly when the protocol generator "
        + "writes no file for it")]
    public void The_runner_fails_a_marked_build_left_without_a_file()
    {
        var source = Orders("[Grpc] [Soap] [Get(\"one\")] public Task Read() => Task.CompletedTask;");
        var writes = Run(Compile(source)).Result.GeneratedTrees.Length > 0;

        var (exit, text, _) = Execute(source);

        Assert.Equal(!writes, text.Contains("PRECOMPILE002: generator Neemle.ApiLite.Generator.ProtocolGenerator"));
        Assert.Equal(writes ? 0 : 1, exit);
    }

    [Fact(DisplayName = "[APIL-236 AC1, AC5] no marker, or a Grpc attribute that is not ApiLite's, is not "
        + "PRECOMPILE002")]
    public void Silence_on_an_unmarked_source_passes()
    {
        var foreign =
            Orders("[Other.Grpc] [System.Obsolete] [Get(\"one\")] public Task Read() => Task.CompletedTask;")
            + "namespace Other { public sealed class GrpcAttribute : System.Attribute; }";

        foreach (var declared in new[] { Unmarked, foreign })
        {
            var (exit, text) = Finish(declared, new ProtocolGenerator().AsSourceGenerator());

            Assert.Equal(0, exit);
            Assert.DoesNotContain("PRECOMPILE002", text);
        }
    }

    [Fact(DisplayName = "[APIL-236 AC5] a run without the protocol generator owes no file for a marker")]
    public void A_run_without_the_generator_owes_nothing() => Assert.Equal(0, Finish(Marked).Exit);
}
