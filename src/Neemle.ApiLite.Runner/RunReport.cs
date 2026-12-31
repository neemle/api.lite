using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Runner;

// What the runner says and writes about the run whose output it keeps.
internal static class RunReport
{
    const string Reference = "a reference it needs is probably missing from refs.txt";

    // What must be declared for a generator to owe a file, what to say when it wrote none, and the generator.
    static readonly (Func<ApiRun, IReadOnlyList<SyntaxTree>, bool> Declares, string Declared, string Why,
        string Generator)[] Markers =
    {
        (Written(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?ApiController(?:Attribute)?\b"), "a [ApiController] type",
            Reference, "Neemle.ApiLite.Generator.ApiGenerator"),
        (Written(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?McpToolHost(?:Attribute)?\b"), "a [McpToolHost] type",
            Reference, "Neemle.ApiLite.Generator.McpToolGenerator"),
        // Asked of the symbols and not of the text, since other libraries have attributes named Grpc and Soap too, and
        // of the compilation the run read, since another generator's file may be what binds a marker.
        ((run, _) => ProtocolGenerator.Marks(run.Read), "a [Grpc] or [Soap] method",
            "this package version writes no file for that protocol yet, or a reference it needs is missing from "
            + "refs.txt", "Neemle.ApiLite.Generator.ProtocolGenerator"),
    };

    // A declaration read from the text of the sources.
    static Func<ApiRun, IReadOnlyList<SyntaxTree>, bool> Written(string marker)
    {
        var pattern = new Regex(marker);
        return (_, sources) => sources.Any(t => pattern.IsMatch(t.GetText().ToString()));
    }

    public static int Finish(ApiRun run, IReadOnlyList<SyntaxTree> sources, string outDir, TextWriter output)
    {
        var failed = false;
        foreach (var result in run.Result.Results) failed |= Problems(result, output);
        if (failed || Silent(run, sources, output)) return 1;

        OutputTree.Write(outDir, run.Files);
        output.WriteLine($"ApiLiteRunner : {run.Files.Count} generated file(s) in {outDir}");
        return 0;
    }

    static bool Problems(GeneratorRunResult run, TextWriter output)
    {
        var failed = run.Exception is not null;
        if (run.Exception is { } thrown)
        {
            var type = run.Generator.GetGeneratorType().FullName;
            output.WriteLine($"ApiLiteRunner : error PRECOMPILE001: generator {type} "
                + $"threw {thrown.GetType().Name}: {FirstLine(thrown.Message)}");
            output.WriteLine(thrown.ToString());
        }
        foreach (var d in run.Diagnostics)
        {
            if (d.Severity is DiagnosticSeverity.Hidden or DiagnosticSeverity.Info) continue;
            if (d.Severity == DiagnosticSeverity.Error) failed = true;
            output.WriteLine(Format(d));
        }
        return failed;
    }

    // A generator that wrote nothing although the sources declare what it is for; the first one is reported.
    static bool Silent(ApiRun run, IReadOnlyList<SyntaxTree> sources, TextWriter output)
    {
        foreach (var (declares, declared, why, generator) in Markers)
        {
            var runs = run.Result.Results.Where(r => r.Generator.GetGeneratorType().FullName == generator).ToList();
            if (runs.Count == 0 || runs.Any(r => r.GeneratedSources.Length > 0)) continue;
            if (!declares(run, sources)) continue;
            output.WriteLine($"ApiLiteRunner : error PRECOMPILE002: generator {generator} emitted no file although the "
                + $"sources declare {declared}; {why}.");
            return true;
        }
        return false;
    }

    public static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    // The canonical MSBuild origin, path(line,column) with 1-based positions of the start of the span: the Exec task
    // that runs this program reads a line in that form as a build warning or error, whatever the importance of its
    // standard output. GetLineSpan().ToString() writes "path: (l,c)-(l,c)", which no reader of canonical lines
    // recognises.
    public static string Format(Diagnostic d)
    {
        var severity = d.Severity == DiagnosticSeverity.Error ? "error" : "warning";
        return $"{Origin(d.Location)}: {severity} {d.Id}: {d.GetMessage()}";
    }

    static string Origin(Location location)
    {
        if (location == Location.None) return "ApiLiteRunner ";
        var span = location.GetLineSpan();
        var start = span.StartLinePosition;
        return $"{span.Path}({start.Line + 1},{start.Character + 1})";
    }
}
