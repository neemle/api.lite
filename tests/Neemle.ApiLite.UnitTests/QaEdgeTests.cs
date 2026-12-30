using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA): tool declarations that do not compile, or are odd, recorded for the base generator and for
// the head one. Stack frames are removed, so a record differs only where a generator says or writes something else.
public sealed class QaEdgeTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Edge
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            public sealed record Dup(string A, string A);
            public sealed record Bad(Missing M, string T);
            public sealed record Box<T>(T Value, string Label);
            public sealed record Loop(Loop? Next, string T);
            public sealed record Cyc(List<Cyc> Kids, Missing M);
            public sealed record Broken(Missing A);
            public sealed record Twice(string Value, string value);
            public sealed record Line(string Label);
            public sealed record OpenList(List<> Items);
            public sealed record OpenRead(IReadOnlyList<> Items);

            /*controller*/
            public sealed class Tools
            {
                /*verb*/
                [McpTool("t.run", Description = "d", Mask = "m", View = typeof(RowView))]
                public Task<Outcome<Row>> Run/*generic*/(/*parameters*/) => throw new NotImplementedException();
            }
            /*host*/
        }
        """;

    private static readonly (string Generic, string Parameters)[] Cases =
    [
        ("", "Missing x"), ("", "List<Missing> x"), ("", "Missing[] x"), ("", "Guid id, Guid id"), ("", "Dup body"),
        ("", "Bad body"), ("", "Clearable<> x"), ("", "Clearable<Missing> x"), ("", "StrictNumeric<Missing> x"),
        ("", "List<> x"), ("", "int[,] x"), ("", "Box<Missing> body"), ("", "__arglist"), ("", "Loop body"),
        ("", "Missing.Deep.Type x"), ("", "IReadOnlyList<Broken> rows"), ("", "(Guid, Missing) t"),
        ("", "string x = 5"), ("", "[CurrentUser] Missing u"), ("", "[CurrentPat] Missing p, Missing q"),
        ("", "CancellationToken ct, CancellationToken ct"), ("", "this int x"), ("", "params Missing[] rest"),
        ("", "var x"), ("", "string"), ("", "Guid? id, Nullable<Missing> n"), ("", "int?? x"), ("", "Twice body"),
        ("<T>", "T x, List<T> y"), ("<T>", "Box<T> body"), ("", "Cyc body"), ("", "List<Line>[] x"),
        ("", "Line body, Missing m"), ("", "Missing m, Line body"), ("", "ref Line body"),
        ("", "IReadOnlyList<Line?> rows, Guid rows"), ("", "Line a, Line b"), ("", "Line? body = null"),
        ("", "IReadOnlyList<> x"), ("", "OpenList body"), ("", "OpenRead body"), ("", "List<List<>> x"),
        ("", "IEnumerable<> x"), ("", "HashSet<> x"), ("", "Dictionary<,> x"), ("", "Nullable<> x"),
        ("", "Guid id, List<> x, Line line"), ("", "Line line, IReadOnlyList<> x"),
    ];

    [Fact]
    public void Record()
    {
        var folder = Path.Combine(LibraryTree.Root, ".dev-temp", "qa-edge");
        Directory.CreateDirectory(folder);
        var thrown = 0;
        var wrappers = 0;
        for (var at = 0; at < Cases.Length; at++)
        foreach (var (mode, host) in new[]
                 {
                     ("host", "[McpToolHost] public partial class Host : McpHost;"), ("nohost", ""),
                     ("rest", "[McpToolHost] public partial class Host : McpHost;"),
                 })
        {
            var (generic, parameters) = Cases[at];
            var source = Source.Replace("/*generic*/", generic, StringComparison.Ordinal)
                .Replace("/*parameters*/", parameters, StringComparison.Ordinal)
                .Replace("/*host*/", host, StringComparison.Ordinal)
                .Replace("/*controller*/", mode == "rest" ? "[ApiController]" : "", StringComparison.Ordinal)
                .Replace("/*verb*/", mode == "rest" ? "[Post(\"x\")]" : "", StringComparison.Ordinal);
            var text = Told(GeneratorCompileHarness.Compile(
                "Edge", source, McpGoldenReferences.All(), uniqueName: false));
            File.WriteAllText(Path.Combine(folder, $"{mode}-{at:D2}.txt"), parameters + "\n" + text);
            if (text.Contains("\nEXCEPTION ", StringComparison.Ordinal))
            {
                thrown++;
                Console.WriteLine($"QAEDGE threw {mode}-{at:D2} ({parameters}) " + string.Join(" ; ",
                    text.Split('\n').Where(x => x.StartsWith("EXCEPTION ", StringComparison.Ordinal))));
            }

            if (text.Contains("-- ApiLite.McpTools.g.cs", StringComparison.Ordinal)) wrappers++;
        }

        Console.WriteLine($"QAEDGE records={Cases.Length * 3} withWrapper={wrappers} withException={thrown}");
    }

    private static string Told(CSharpCompilation compilation)
    {
        var driver = GeneratorCompileHarness.NewDriver(
                BuildProperties.None, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
                new SeenMembersGenerator(), new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var text = new StringBuilder("\n");
        foreach (var run in driver.GetRunResult().Results)
        {
            text.Append("== ").Append(run.Generator.GetGeneratorType().Name).Append('\n');
            if (run.Exception is { } failure)
                text.Append("EXCEPTION ").Append(run.Generator.GetGeneratorType().Name).Append(' ')
                    .Append(failure.GetType().Name).Append('\n');
            if (!run.Diagnostics.IsDefault)
                foreach (var told in run.Diagnostics.Where(x => x.Id != "CS8785").Select(x => x.ToString())
                             .Order(StringComparer.Ordinal))
                    text.Append("DIAG ").Append(told).Append('\n');
            if (run.GeneratedSources.IsDefault) continue;
            foreach (var source in run.GeneratedSources.OrderBy(x => x.HintName, StringComparer.Ordinal))
                text.Append("-- ").Append(source.HintName).Append('\n').Append(source.SourceText).Append('\n');
        }

        foreach (var error in output.GetDiagnostics()
                     .Where(x => x.Severity == DiagnosticSeverity.Error)
                     .Select(x => x.Id + " " + x.Location.GetLineSpan().StartLinePosition).Order(StringComparer.Ordinal))
            text.Append("COMPILE ").Append(error).Append('\n');
        return Regex.Replace(text.ToString().Replace("\r", "", StringComparison.Ordinal), "[0-9a-fA-F]{32,}", "G");
    }
}
