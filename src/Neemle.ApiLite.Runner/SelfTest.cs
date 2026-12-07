using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Runner;

public sealed class PlantedThrowingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, static (_, _) => throw new InvalidOperationException("planted failure"));
}

public sealed class PlantedErrorGenerator : IIncrementalGenerator
{
    static readonly DiagnosticDescriptor Planted =
        new("PLANTED1", "planted", "planted error {0}", "Neemle.ApiLite.Runner", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) =>
            spc.ReportDiagnostic(Diagnostic.Create(Planted, Location.None, "x")));
}

public sealed class PlantedEmittingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, static (spc, _) =>
            spc.AddSource("Planted.g.cs", "// planted\nclass Planted { }\n"));
}

public sealed class PlantedOptionReadingGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, static (spc, options) =>
        {
            options.GlobalOptions.TryGetValue("build_property.ApiLiteProbe", out var value);
            spc.AddSource("Option.g.cs", "// option=[" + value + "]\n");
        });
}

// The runner's entry point as the self-test calls it: Runner.Execute, or a stand-in a unit test hands in to make the
// self-test see a runner that misbehaves.
internal delegate int RunnerEntry(string[] args, IReadOnlyList<ISourceGenerator> generators, TextWriter output);

public static class SelfTest
{
    public static int Run() => new Session(null).Run();

    internal static int Run(RunnerEntry entry) => new Session(entry).Run();
}
