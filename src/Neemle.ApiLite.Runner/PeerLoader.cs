using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Runner;

// The generators of the project's analyzers, all but ApiLite's own. An assembly the runner cannot use is one warning.
internal static class PeerLoader
{
    static readonly string Own = typeof(Neemle.ApiLite.Generator.ApiGenerator).Assembly.GetName().Name!;
    static readonly Version Compiler = typeof(Compilation).Assembly.GetName().Version!;

    public static ImmutableArray<ISourceGenerator> Load(IReadOnlyList<string> analyzers, TextWriter output)
    {
        var loader = new PeerAssemblyLoader();
        foreach (var path in analyzers) loader.AddDependencyLocation(path);
        return analyzers
            .Where(p => !Path.GetFileNameWithoutExtension(p).Equals(Own, StringComparison.OrdinalIgnoreCase))
            .SelectMany(p => Generators(p, loader, output))
            .ToImmutableArray();
    }

    static ImmutableArray<ISourceGenerator> Generators(string path, PeerAssemblyLoader loader, TextWriter output)
    {
        var failures = new List<string>();
        var reference = new AnalyzerFileReference(path, loader);
        reference.AnalyzerLoadFailed += (_, e) => failures.Add(RunReport.FirstLine(e.Message));
        var generators = reference.GetGenerators(LanguageNames.CSharp);
        if (generators.IsEmpty && failures.Count == 0) return generators;
        if (NewerCompiler(path) is { } needed)
        {
            Warn(output, path, $"it needs compiler {needed}, the runner has {Compiler}");
            return ImmutableArray<ISourceGenerator>.Empty;
        }
        if (failures.Count > 0) Warn(output, path, failures[0]);
        return generators;
    }

    static void Warn(TextWriter output, string path, string why) =>
        output.WriteLine($"ApiLiteRunner : warning PRECOMPILE010: cannot load a generator of '{path}': {why}. "
            + "ApiLite does not read what it adds.");

    // The compiler version the assembly was built against, when it is newer than the one the runner loaded.
    static Version? NewerCompiler(string path)
    {
        try
        {
            using var image = new PEReader(File.OpenRead(path));
            var metadata = image.GetMetadataReader();
            return metadata.AssemblyReferences.Select(metadata.GetAssemblyReference)
                .Where(r => metadata.GetString(r.Name) == "Microsoft.CodeAnalysis")
                .Select(r => r.Version).FirstOrDefault(v => v > Compiler);
        }
        catch (Exception)
        {
            // A file whose references cannot be read: its load failure says what is wrong with it.
            return null;
        }
    }
}
