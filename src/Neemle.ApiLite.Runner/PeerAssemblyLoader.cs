using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Runner;

// Loads the other generators as the compiler does: one load context for each analyzer directory, so two of them can
// hold private dependencies of the same simple name. The compiler and the framework are the runner's own.
internal sealed class PeerAssemblyLoader : IAnalyzerAssemblyLoader
{
    static readonly string Framework = RuntimeEnvironment.GetRuntimeDirectory();

    readonly Dictionary<string, AssemblyLoadContext> contexts = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> byName = new(StringComparer.OrdinalIgnoreCase);

    public void AddDependencyLocation(string fullPath) =>
        byName.TryAdd(Path.GetFileNameWithoutExtension(fullPath), fullPath);

    public Assembly LoadFromPath(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath)!;
        if (!contexts.TryGetValue(directory, out var context))
            contexts[directory] = context = new PeerLoadContext(directory, this);
        return context.LoadFromAssemblyPath(fullPath);
    }

    // The analyzer path that carries an assembly of this simple name, when one of the project's analyzers does.
    public string? Location(string simpleName) => byName.GetValueOrDefault(simpleName);

    public static bool IsHost(string simpleName) =>
        simpleName is "Microsoft.CodeAnalysis" or "Microsoft.CodeAnalysis.CSharp"
        || File.Exists(Path.Combine(Framework, simpleName + ".dll"))
        // MUTANT M5: what the runner itself can load wins over the peer's own copy.
        || File.Exists(Path.Combine(AppContext.BaseDirectory, simpleName + ".dll"));
}
