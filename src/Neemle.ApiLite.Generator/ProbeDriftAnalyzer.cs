#pragma warning disable
// THROWAWAY (APIL-40 design probe), never merged: run the ApiLite generators again on the FINAL compilation without
// ApiLite's own trees, so peer output is visible to them, and compare with what is in the compilation.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Generator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ProbeDriftAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Report = new(
        "APIPROBE", "probe", "{0}", "Probe", DiagnosticSeverity.Warning, true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Report];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Run);
    }

    private static void Run(CompilationAnalysisContext c)
    {
        var watch = Stopwatch.StartNew();
        ISourceGenerator[] generators =
        [
            new ApiGenerator().AsSourceGenerator(), new McpToolGenerator().AsSourceGenerator(),
            new OpenApiGenerator().AsSourceGenerator(), new ValidationGenerator().AsSourceGenerator(),
            new RegistrationGenerator().AsSourceGenerator(), new JsonCodecGenerator().AsSourceGenerator(),
            new SeenMembersGenerator().AsSourceGenerator(),
        ];
        var names = generators.Select(g => "/" + g.GetGeneratorType().FullName + "/").ToArray();
        static string Norm(SyntaxTree t) => "/" + t.FilePath.Replace('\\', '/');
        var own = c.Compilation.SyntaxTrees.Where(t => names.Any(n => Norm(t).Contains(n))).ToList();
        var input = c.Compilation.RemoveSyntaxTrees(own);
        var driver = CSharpGeneratorDriver.Create(
            generators, c.Options.AdditionalFiles, (CSharpParseOptions)input.SyntaxTrees.First().Options,
            new Unmasked(c.Options.AnalyzerConfigOptionsProvider));
        var result = driver.RunGenerators(input, c.CancellationToken).GetRunResult();
        var drift = new List<string>();
        var matched = new HashSet<SyntaxTree>();
        foreach (var run in result.Results)
        {
            foreach (var source in run.GeneratedSources)
            {
                var tail = "/" + run.Generator.GetGeneratorType().FullName + "/" + source.HintName;
                var had = own.FirstOrDefault(t => Norm(t).EndsWith(tail, StringComparison.Ordinal));
                if (had is null) { drift.Add("missing:" + source.HintName); continue; }
                matched.Add(had);
                var before = had.GetText().ToString().Split('\n');
                var after = source.SourceText.ToString().Split('\n');
                if (before.SequenceEqual(after)) continue;
                var at = 0;
                while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                drift.Add(source.HintName + "@" + (at + 1) + " was<" + Line(before, at) + "> now<" + Line(after, at) + ">");
            }
        }
        drift.AddRange(own.Where(t => !matched.Contains(t)).Select(t => "extra:" + Norm(t).Split('/').Last()));
        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).Distinct();
        var thrown = result.Results.Where(r => r.Exception is not null).Select(r => r.Generator.GetGeneratorType().Name);
        c.ReportDiagnostic(Diagnostic.Create(Report, Location.None,
            $"own={own.Count} drift={drift.Count} errors=[{string.Join(",", errors)}] threw=[{string.Join(",", thrown)}] " +
            $"ms={watch.ElapsedMilliseconds} {string.Join(" ## ", drift.Take(6))}"));
    }

    private static string Line(string[] lines, int at)
    {
        var text = at < lines.Length ? lines[at].Trim() : "";
        return text.Length > 110 ? text.Substring(0, 110) : text;
    }

    // Under ApiLitePreCompile the compiler's options stand the generators down; the second run must not.
    private sealed class Unmasked(AnalyzerConfigOptionsProvider inner) : AnalyzerConfigOptionsProvider
    {
        private sealed class Options(AnalyzerConfigOptions inner) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                if (key == "build_property.ApiLitePreCompile") { value = null; return false; }
                return inner.TryGetValue(key, out value);
            }
        }

        public override AnalyzerConfigOptions GlobalOptions => new Options(inner.GlobalOptions);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Options(inner.GetOptions(tree));
        public override AnalyzerConfigOptions GetOptions(AdditionalText file) => new Options(inner.GetOptions(file));
    }
}
