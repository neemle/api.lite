using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolNamePipelineTests : IDisposable
{
    private static readonly string Refusable = Controller("OrdersController", """
        [Grpc] [Soap] [Get("one")] public Task<IResult> Читати() => null!;
        """);

    private static readonly string Carried = Controller("OrdersController", """
        [Grpc] [Get("one")] public Task<Outcome<string>> Read() => null!;
        """);

    private readonly string root = Path.Combine(Path.GetTempPath(), "apilite-names-" + Guid.NewGuid().ToString("N"));

    public ProtocolNamePipelineTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, text);
        return path;
    }

    private (int Exit, string Text) Runner(string declarations)
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var sources = Write("sources.txt", Write("Shop.cs", Shop(declarations)) + "\n"
            + Write("Markers.cs", Markers) + "\n");
        var references = Write("refs.txt", string.Join("\n", platform));
        var output = new StringWriter();
        var exit = Neemle.ApiLite.Runner.Runner.Execute(
            [Path.Combine(root, "out"), sources, references],
            Neemle.ApiLite.Runner.Runner.DefaultGenerators(), output);
        return (exit, output.ToString());
    }

    [Fact(DisplayName = "[APIL-273 AC5] the pre-compile runner reports the same errors as the compiler")]
    public void The_runner_reports_the_same_errors()
    {
        var compiled = Driver(Compile(Refusable)).GetRunResult().Diagnostics;

        var (exit, text) = Runner(Refusable);

        Assert.Equal(1, exit);
        Assert.Equal(4, compiled.Length);
        Assert.All(compiled, d => Assert.Contains("error APILITE069: " + d.GetMessage(), text));
    }

    [Fact(DisplayName = "[APIL-273 AC5] the error is on the marker")]
    public void The_error_is_on_the_marker()
    {
        var compiled = Driver(Compile(Refusable)).GetRunResult().Diagnostics;

        Assert.All(compiled, d => Assert.Contains(
            Shop(Refusable).Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length),
            new[] { "Grpc", "Soap" }));
    }

    [Fact(DisplayName = "[APIL-273 AC5] REST is built for an action a protocol refuses, with no error of its own")]
    public void Rest_builds_the_refused_action()
    {
        var outcome = GeneratorCompileHarness.Run(
            Compile(Refusable), BuildProperties.None, new ApiGenerator(), new ProtocolGenerator());

        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE069", d.Id));
        Assert.Contains(
            "\"/api/v1/OrdersController/one\"", outcome.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "[APIL-273] an unrelated edit leaves every read of names unchanged")]
    public void An_unrelated_edit_keeps_the_names()
    {
        var compilation = Compile(Carried);
        var driver = Driver(compilation);

        driver = driver.RunGenerators(GeneratorCompileHarness.Compiles(compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"))));

        var read = PipelineFixture.Read(driver, ProtocolGenerator.NamesStep);
        Assert.Equal(IncrementalStepRunReason.Unchanged, Assert.Single(read).Reason);
        Assert.Null(PipelineFixture.Retained(read[0].Value));
    }

    [Fact(DisplayName = "[APIL-273] under ApiLitePreCompile=true no name is read and nothing is reported")]
    public void Stood_down_it_reads_no_name()
    {
        var driver = Driver(Compile(Refusable), PipelineFixture.StoodDown);

        Assert.Empty(PipelineFixture.Read(driver, ProtocolGenerator.NamesStep));
        Assert.Empty(driver.GetRunResult().Diagnostics);
    }
}
