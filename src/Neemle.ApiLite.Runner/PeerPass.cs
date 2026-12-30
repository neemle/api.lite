// THROWAWAY PROTOTYPE (APIL-40 option G probe), never merged: run the project's other generators in the runner and
// show ApiLite their output as input, without ever compiling it.
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

internal sealed class PeerPass
{
    readonly List<ISourceGenerator> generators = [];
    GeneratorDriver driver = null!;
    readonly CSharpParseOptions parse;
    readonly TextWriter output;

    PeerPass(CSharpParseOptions parse, TextWriter output) { this.parse = parse; this.output = output; }

    public int Count => generators.Count;

    public static PeerPass? Read(string list, CSharpParseOptions parse, TextWriter output)
    {
        var lines = File.ReadAllLines(list);
        List<string> Of(string key) => lines.Where(l => l.StartsWith(key + "=", StringComparison.Ordinal))
            .Select(l => l[(key.Length + 1)..]).Where(File.Exists).Distinct(StringComparer.Ordinal).ToList();
        var pass = new PeerPass(parse, output);
        var analyzers = Of("PeerAnalyzer");
        var byName = analyzers.GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var loader = new Loader(byName);
        foreach (var path in analyzers)
        {
            if (Path.GetFileName(path) == "Neemle.ApiLite.Generator.dll") continue;
            var reference = new AnalyzerFileReference(path, loader);
            reference.AnalyzerLoadFailed += (_, e) => output.WriteLine(
                $"ApiLiteRunner : warning PRECOMPILE010: cannot load a generator of {path}: {e.ErrorCode} {e.Message.Split('\n')[0]}");
            pass.generators.AddRange(reference.GetGenerators(LanguageNames.CSharp));
        }
        if (pass.generators.Count == 0) return null;
        var configs = Of("PeerConfig").Select(p => AnalyzerConfig.Parse(File.ReadAllText(p), p)).ToList();
        var texts = Of("PeerAdditional").Select(p => (AdditionalText)new FileText(p)).ToImmutableArray();
        pass.driver = CSharpGeneratorDriver.Create(
            pass.generators, texts, parse, new Configs(AnalyzerConfigSet.Create(configs)));
        output.WriteLine($"ApiLiteRunner : PEERS generators={pass.generators.Count} "
            + string.Join(",", pass.generators.Select(g => g.GetGeneratorType().Name)));
        return pass;
    }

    // What the other generators add to this compilation. Their diagnostics are the compiler's to report, not ours.
    public List<(string Path, string Text)> Run(CSharpCompilation compilation)
    {
        driver = driver.RunGenerators(compilation);
        var result = new List<(string, string)>();
        foreach (var run in driver.GetRunResult().Results)
        {
            if (run.Exception is not null)
                output.WriteLine($"ApiLiteRunner : warning PRECOMPILE011: generator "
                    + $"{run.Generator.GetGeneratorType().FullName} threw {run.Exception.GetType().Name}: {run.Exception.Message.Split('\n')[0]}");
            foreach (var s in run.GeneratedSources)
                result.Add(($"/apilite-peers/{run.Generator.GetGeneratorType().FullName}/{s.HintName}", s.SourceText.ToString()));
        }
        return result;
    }

    public CSharpCompilation With(CSharpCompilation source, IEnumerable<(string Path, string Text)> files) =>
        source.AddSyntaxTrees(files.Select(f => CSharpSyntaxTree.ParseText(SourceText.From(f.Text, System.Text.Encoding.UTF8), parse, f.Path)));

    sealed class FileText(string path) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            SourceText.From(File.ReadAllText(path), System.Text.Encoding.UTF8);
    }

    sealed class Configs(AnalyzerConfigSet set) : AnalyzerConfigOptionsProvider
    {
        sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
        {
            readonly ImmutableDictionary<string, string> map = values.WithComparers(AnalyzerConfigOptions.KeyComparer);
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
                map.TryGetValue(key, out value);
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(set.GlobalConfigOptions.AnalyzerOptions);
        AnalyzerConfigOptions For(string path) => new Options(
            set.GetOptionsForSourcePath(path).AnalyzerOptions.SetItems(set.GlobalConfigOptions.AnalyzerOptions));
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => For(tree.FilePath);
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => For(textFile.Path);
    }

    // Each analyzer directory has its own load context, as in the compiler: a peer's private dependency does not meet
    // ApiLite's. The compiler assemblies are the runner's own.
    sealed class Loader(Dictionary<string, string> byName) : IAnalyzerAssemblyLoader
    {
        readonly Dictionary<string, Context> contexts = new(StringComparer.Ordinal);

        public void AddDependencyLocation(string fullPath) { }

        public Assembly LoadFromPath(string fullPath)
        {
            var dir = Path.GetDirectoryName(fullPath)!;
            if (!contexts.TryGetValue(dir, out var context)) contexts[dir] = context = new Context(dir, byName);
            return context.LoadFromAssemblyPath(fullPath);
        }

        sealed class Context(string dir, Dictionary<string, string> byName) : AssemblyLoadContext
        {
            protected override Assembly? Load(AssemblyName name)
            {
                if (name.Name is null or "Microsoft.CodeAnalysis" or "Microsoft.CodeAnalysis.CSharp") return null;
                var local = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(local)) return LoadFromAssemblyPath(local);
                return byName.TryGetValue(name.Name, out var path) ? LoadFromAssemblyPath(path) : null;
            }
        }
    }
}
