using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Runner;

// One run of the ApiLite generators over a compilation, as the compiler would run them: a fresh driver every time.
internal sealed class ApiPass(
    string outDir, IReadOnlyList<ISourceGenerator> generators, CSharpParseOptions parse,
    IReadOnlyDictionary<string, string> buildProperties)
{
    public ApiRun Run(CSharpCompilation compilation)
    {
        var driver = CSharpGeneratorDriver.Create(
            generators, additionalTexts: null, parseOptions: parse,
            optionsProvider: new GlobalOptionsProvider(buildProperties));
        var result = driver.RunGenerators(compilation).GetRunResult();
        var files = result.Results.SelectMany(run => run.GeneratedSources.Select(source => (
            Path: Path.GetFullPath(Path.Combine(outDir, run.Generator.GetGeneratorType().FullName!, source.HintName)),
            Text: source.SourceText)));
        return new ApiRun(result, files.ToList(), compilation);
    }
}
