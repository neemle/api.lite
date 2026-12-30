using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Runner;

// The project's other generators, run in this process with the inputs the compiler gives them. What they add is read
// by the ApiLite generators and written nowhere; their diagnostics are the compiler's to report.
internal sealed class PeerDriver(
    ImmutableArray<ISourceGenerator> generators, ImmutableArray<AdditionalText> texts, CSharpParseOptions parse,
    AnalyzerConfigOptionsProvider options)
{
    // Null when there is no list, or no generator besides ApiLite's own.
    public static PeerDriver? Open(string? listFile, CSharpParseOptions parse, TextWriter output)
    {
        if (listFile is null || !File.Exists(listFile)) return null;
        var list = PeerList.Read(listFile);
        var generators = PeerLoader.Load(list.Analyzers, output);
        if (generators.IsEmpty) return null;
        var configs = list.Configs.Select(p => AnalyzerConfig.Parse(File.ReadAllText(p), p)).ToList();
        return new PeerDriver(
            generators, list.Additional.Select(p => (AdditionalText)new PeerAdditionalText(p)).ToImmutableArray(),
            parse, new PeerConfigOptions(AnalyzerConfigSet.Create(configs)));
    }

    // A fresh driver, as the compiler's one run has.
    public PeerRun Run(CSharpCompilation compilation)
    {
        var driver = CSharpGeneratorDriver.Create(generators, texts, parse, options);
        var results = driver.RunGenerators(compilation).GetRunResult().Results;
        var files = results.SelectMany(run => run.GeneratedSources.Select(source => (
            Path: string.Join("/", "apilite-peers", run.Generator.GetGeneratorType().Assembly.GetName().Name,
                run.Generator.GetGeneratorType().FullName, source.HintName),
            Text: source.SourceText)));
        var thrown = results.Where(run => run.Exception is not null)
            .Select(run => (run.Generator.GetGeneratorType().FullName!, run.Exception!));
        // MUTANT M4: the peer files are written where the targets below compile them.
        foreach (var (path, text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text.ToString());
        }
        return new PeerRun(files.ToList(), thrown.ToList());
    }

    // The compilation with these files added as generator output.
    public CSharpCompilation With(
        CSharpCompilation source, IReadOnlyList<(string Path, Microsoft.CodeAnalysis.Text.SourceText Text)> files) =>
        source
            .WithOptions(source.Options.WithSyntaxTreeOptionsProvider(
                new PeerTreeOptions(files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal))))
            .AddSyntaxTrees(files.Select(f => CSharpSyntaxTree.ParseText(f.Text, parse, f.Path)));
}
