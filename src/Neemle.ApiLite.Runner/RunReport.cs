using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Runner;

// What the runner says and writes about the run whose output it keeps.
internal static class RunReport
{
    static readonly (Regex Marker, string Label, string Generator)[] Markers =
    {
        (new(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?ApiController(?:Attribute)?\b"), "ApiController",
            "Neemle.ApiLite.Generator.ApiGenerator"),
        (new(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?McpToolHost(?:Attribute)?\b"), "McpToolHost",
            "Neemle.ApiLite.Generator.McpToolGenerator"),
    };

    public static int Finish(ApiRun run, IReadOnlyList<SyntaxTree> sources, string outDir, TextWriter output)
    {
        var failed = false;
        foreach (var result in run.Result.Results) failed |= Problems(result, output);
        if (failed || Silent(run.Result, sources, output)) return 1;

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

    // A generator that wrote nothing although the sources declare the type it is for; the first one is reported.
    static bool Silent(GeneratorDriverRunResult result, IReadOnlyList<SyntaxTree> sources, TextWriter output)
    {
        var texts = sources.Select(t => t.GetText().ToString()).ToList();
        foreach (var (marker, label, generator) in Markers)
        {
            var runs = result.Results.Where(r => r.Generator.GetGeneratorType().FullName == generator).ToList();
            if (runs.Count == 0 || runs.Any(r => r.GeneratedSources.Length > 0)) continue;
            if (!texts.Any(t => marker.IsMatch(t))) continue;
            output.WriteLine($"ApiLiteRunner : error PRECOMPILE002: generator {generator} emitted no file although the "
                + $"sources declare a [{label}] type; a reference it needs is probably missing from refs.txt.");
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
