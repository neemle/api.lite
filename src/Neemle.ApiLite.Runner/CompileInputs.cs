using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

// The compile items and references of the two list files; null after the first one that cannot be taken is reported.
internal static class CompileInputs
{
    public static List<SyntaxTree>? Trees(string list, CSharpParseOptions parse, TextWriter output)
    {
        var trees = new List<SyntaxTree>();
        foreach (var path in File.ReadAllLines(list).Where(l => l.Length > 0))
        {
            if (!File.Exists(path))
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE003: the compile item '{path}' does not exist.");
                return null;
            }
            // The text keeps its encoding, as in the compiler: a generator may write its own file with it.
            using var stream = File.OpenRead(path);
            var tree = CSharpSyntaxTree.ParseText(SourceText.From(stream), parse, path);
            var syntaxError = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (syntaxError is not null)
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE005: the compile item '{path}' does not parse "
                    + $"({RunReport.Format(syntaxError)}); generating from a partial tree would emit a different "
                    + "output than the compiler's own run.");
                return null;
            }
            trees.Add(tree);
        }
        return trees;
    }

    public static List<MetadataReference>? References(string list, TextWriter output)
    {
        var references = new List<MetadataReference>();
        foreach (var path in File.ReadAllLines(list).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal))
        {
            if (!File.Exists(path))
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE004: the reference '{path}' does not exist.");
                return null;
            }
            references.Add(MetadataReference.CreateFromFile(path));
        }
        return references;
    }
}
