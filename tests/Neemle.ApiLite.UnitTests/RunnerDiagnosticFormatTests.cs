using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-70: in pre-compile mode MSBuild reads the lines the runner prints through the Exec task that starts it, and it
// recognises a diagnostic only in the canonical form "path(line,column): warning ID: message". The runner used to print
// a located diagnostic as "path: (l,c)-(l,c): warning ID: message", which no build reads as a warning, so APILITE030
// (and every other located generator diagnostic) was not a build warning in that mode.
[Trait("Layer", "Unit")]
public sealed class RunnerDiagnosticFormatTests
{
    // The descriptors are this test's own, in no analyzer package: there is no release-tracking file to list them in.
#pragma warning disable RS2008
    private static readonly DiagnosticDescriptor Located = new(
        "TEST001", "t", "the class '{0}' is marked", "Test", DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor Unlocated = new(
        "TEST002", "t", "no place to point at", "Test", DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor Broken = new(
        "TEST003", "t", "the class '{0}' is refused", "Test", DiagnosticSeverity.Error, true);
#pragma warning restore RS2008

    // Reports a warning at the name of the first class, one with no location, and an error at the same name.
    private sealed class Reporter : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, compilation) =>
            {
                var tree = compilation.SyntaxTrees.First();
                var name = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First().Identifier;
                spc.ReportDiagnostic(Diagnostic.Create(Located, name.GetLocation(), name.Text));
                spc.ReportDiagnostic(Diagnostic.Create(Unlocated, Location.None));
                spc.ReportDiagnostic(Diagnostic.Create(Broken, name.GetLocation(), name.Text));
            });
    }

    private static Type Runner()
    {
        var found = new List<string>();
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var runner = Path.Combine(dir.FullName, "src", "Neemle.ApiLite.Runner", "bin");
            if (!Directory.Exists(runner)) continue;
            found.AddRange(Directory.GetFiles(runner, "Neemle.ApiLite.Runner.dll", SearchOption.AllDirectories));
            break;
        }
        var release = AppContext.BaseDirectory.Contains("Release", StringComparison.Ordinal);
        var configuration = release ? "Release" : "Debug";
        var path = Assert.Single(found, f => f.Contains(configuration, StringComparison.Ordinal));
        return Assembly.LoadFrom(path).GetType("Neemle.ApiLite.Runner.Runner")!;
    }

    private static string[] Lines(string log) => [.. log.Split('\n').Select(l => l.TrimEnd('\r'))];

    private static (string Path, string Log) Run()
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-runner-format-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var source = Path.Combine(work, "Rows.cs");
            File.WriteAllText(source, "\n\npublic class Marked { }\n");
            File.WriteAllText(Path.Combine(work, "sources.txt"), source + "\n");
            var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            File.WriteAllText(Path.Combine(work, "refs.txt"), string.Join("\n", platform) + "\n");
            File.WriteAllText(Path.Combine(work, "options.txt"), "\n");
            var output = new StringWriter();
            Runner().GetMethod("Execute")!.Invoke(null,
            [
                new[]
                {
                    Path.Combine(work, "out"), Path.Combine(work, "sources.txt"), Path.Combine(work, "refs.txt"),
                    "@" + Path.Combine(work, "options.txt"),
                },
                new List<ISourceGenerator> { new Reporter().AsSourceGenerator() },
                output,
            ]);
            return (source, output.ToString());
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact(DisplayName = "a located diagnostic is printed as path(line,column): warning ID: message, the form MSBuild "
                        + "reads")]
    public void A_located_warning_is_canonical()
    {
        var (source, log) = Run();

        // The class name starts at line 3, column 14 (1-based).
        Assert.Contains($"{source}(3,14): warning TEST001: the class 'Marked' is marked", Lines(log));
    }

    [Fact(DisplayName = "a located error is canonical too, and no line keeps the span form path: (l,c)-(l,c)")]
    public void A_located_error_is_canonical_and_the_span_form_is_gone()
    {
        var (source, log) = Run();

        Assert.Contains($"{source}(3,14): error TEST003: the class 'Marked' is refused", Lines(log));
        Assert.DoesNotMatch(new Regex(@": \(\d+,\d+\)-\(\d+,\d+\): "), log);
    }

    [Fact(DisplayName = "a diagnostic with no location keeps the origin 'ApiLiteRunner '")]
    public void An_unlocated_warning_keeps_its_origin()
    {
        var (_, log) = Run();

        Assert.Contains("ApiLiteRunner : warning TEST002: no place to point at", Lines(log));
    }
}
