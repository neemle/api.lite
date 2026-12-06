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

sealed class Session(RunnerEntry? entry)
{
    const string PlainSource = "public class P { }\n";
    const string ControllerSource = "[ApiController] public class C { }\n";
    const string HostSource = "[McpToolHost] public class H { }\n";
    const string BrokenSource = "public class B { public void M( { }\n";
    const string ValidatedSource =
        "namespace Neemle.ApiLite.Validation { public sealed class RequiredAttribute : System.Attribute { } }\n"
        + "public class Dto { [Neemle.ApiLite.Validation.Required] public string? Name { get; set; } }\n";

    public int Run()
    {
        var failures = new List<string>();
        var work = Path.Combine(Path.GetTempPath(), "apiliterunner-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var src = Path.Combine(work, "C.cs");
            File.WriteAllText(src, ControllerSource);
            var sources = Path.Combine(work, "sources.txt");
            File.WriteAllText(sources, src + "\n");
            var refs = Path.Combine(work, "refs.txt");
            File.WriteAllText(refs, typeof(object).Assembly.Location + "\n");
            var plain = Path.Combine(work, "P.cs");
            File.WriteAllText(plain, PlainSource);
            var plainSources = Path.Combine(work, "plain-sources.txt");
            File.WriteAllText(plainSources, plain + "\n");
            var outDir = Path.Combine(work, "out");

            Check(failures, "a throwing generator", RunOne(outDir, plainSources, refs, new PlantedThrowingGenerator().AsSourceGenerator()),
                1, "PlantedThrowingGenerator", "PRECOMPILE001");
            Check(failures, "an error diagnostic", RunOne(outDir, plainSources, refs, new PlantedErrorGenerator().AsSourceGenerator()),
                1, "error PLANTED1");
            Check(failures, "a missing Neemle.ApiLite.Runtime reference", RunOne(outDir, sources, refs, Runner.DefaultGenerators().ToArray()),
                1, "PRECOMPILE002", "Neemle.ApiLite.Generator.ApiGenerator");

            var host = Path.Combine(work, "H.cs");
            File.WriteAllText(host, HostSource);
            var hostSources = Path.Combine(work, "host-sources.txt");
            File.WriteAllText(hostSources, host + "\n");
            Check(failures, "a missing Neemle.ApiLite.Runtime reference for a McpToolHost type", RunOne(outDir, hostSources, refs, Runner.DefaultGenerators().ToArray()),
                1, "PRECOMPILE002", "Neemle.ApiLite.Generator.McpToolGenerator");

            var broken = Path.Combine(work, "B.cs");
            File.WriteAllText(broken, BrokenSource);
            var brokenSources = Path.Combine(work, "broken-sources.txt");
            File.WriteAllText(brokenSources, broken + "\n");
            Check(failures, "a source with a syntax error", RunOne(outDir, brokenSources, refs, new PlantedEmittingGenerator().AsSourceGenerator()),
                1, "PRECOMPILE005", broken);

            var optionOut = Path.Combine(work, "option-out");
            var withOption = RunOne(optionOut, plainSources, refs, "ApiLiteProbe=carried;value", new PlantedOptionReadingGenerator().AsSourceGenerator());
            Check(failures, "a ApiLite option passed to the runner", withOption, 0, "1 generated file(s)");
            var optionFile = Path.Combine(optionOut, typeof(PlantedOptionReadingGenerator).FullName!, "Option.g.cs");
            if (!File.Exists(optionFile) || !File.ReadAllText(optionFile).Contains("option=[carried;value]", StringComparison.Ordinal))
                failures.Add("a ApiLite option given to the runner did not reach the generator as build_property.ApiLiteProbe");
            var optionsFile = Path.Combine(work, "options.txt");
            File.WriteAllText(optionsFile, "ApiLiteProbe=from-file\n");
            RunOne(optionOut, plainSources, refs, "@" + optionsFile, new PlantedOptionReadingGenerator().AsSourceGenerator());
            if (!File.Exists(optionFile) || !File.ReadAllText(optionFile).Contains("option=[from-file]", StringComparison.Ordinal))
                failures.Add("a ApiLite option given to the runner in an options file did not reach the generator");
            RunOne(optionOut, plainSources, refs, new PlantedOptionReadingGenerator().AsSourceGenerator());
            if (!File.Exists(optionFile) || !File.ReadAllText(optionFile).Contains("option=[]", StringComparison.Ordinal))
                failures.Add("with no option given the generator must see none");

            var dto = Path.Combine(work, "Dto.cs");
            File.WriteAllText(dto, ValidatedSource);
            var dtoSources = Path.Combine(work, "dto-sources.txt");
            File.WriteAllText(dtoSources, dto + "\n");
            var dtoOut = Path.Combine(work, "dto-out");
            Check(failures, "the real ValidationGenerator on a validated type", RunOne(dtoOut, dtoSources, refs, new Neemle.ApiLite.Generator.ValidationGenerator().AsSourceGenerator()),
                0, "1 generated file(s)");
            if (!File.Exists(Path.Combine(dtoOut, "Neemle.ApiLite.Generator.ValidationGenerator", "ApiLite.Validators.g.cs")))
                failures.Add("the real ValidationGenerator emitted no ApiLite.Validators.g.cs for a type with a Required rule");

            var emit = RunOne(outDir, sources, refs, new PlantedEmittingGenerator().AsSourceGenerator());
            Check(failures, "a plain emitting generator", emit, 0, "1 generated file(s)");
            var planted = Path.Combine(outDir, typeof(PlantedEmittingGenerator).FullName!, "Planted.g.cs");
            if (!File.Exists(planted)) failures.Add("the emitting generator's file is not at <out>/<GeneratorTypeFullName>/<hint>");
            else
            {
                var stale = Path.Combine(outDir, "Stale", "Old.g.cs");
                Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
                File.WriteAllText(stale, "old");
                var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(planted, stamp);
                RunOne(outDir, sources, refs, new PlantedEmittingGenerator().AsSourceGenerator());
                if (File.GetLastWriteTimeUtc(planted) != stamp) failures.Add("an unchanged generated file was rewritten (its timestamp moved)");
                if (File.Exists(stale)) failures.Add("a stale file was not removed");
            }
        }
        finally
        {
            Directory.Delete(work, true);
        }

        foreach (var f in failures) Console.WriteLine("SELF-TEST FAIL: " + f);
        Console.WriteLine(failures.Count == 0 ? "Neemle.ApiLite.Runner self-test PASS" : "Neemle.ApiLite.Runner self-test FAIL");
        return failures.Count == 0 ? 0 : 1;
    }

    (int Exit, string Text) RunOne(string outDir, string sources, string refs, params ISourceGenerator[] generators) =>
        RunOne(outDir, sources, refs, "OutputType=Library", generators);

    (int Exit, string Text) RunOne(string outDir, string sources, string refs, string option, params ISourceGenerator[] generators)
    {
        var writer = new StringWriter();
        var args = new[] { outDir, sources, refs, "OutputType=Library", option };
        var code = entry is null ? Runner.Execute(args, generators, writer) : entry(args, generators, writer);
        return (code, writer.ToString());
    }

    static void Check(List<string> failures, string what, (int Exit, string Text) run, int exit, params string[] mustContain)
    {
        if (run.Exit != exit) failures.Add($"{what}: exit {run.Exit}, expected {exit}: {run.Text}");
        foreach (var s in mustContain)
            if (!run.Text.Contains(s, StringComparison.Ordinal)) failures.Add($"{what}: output lacks '{s}': {run.Text}");
    }
}
