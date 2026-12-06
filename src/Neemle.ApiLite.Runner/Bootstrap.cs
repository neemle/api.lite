using System.Reflection;
using System.Runtime.Loader;

namespace Neemle.ApiLite.Runner;

public static class Bootstrap
{
    public const string ProbeKey = "ApiLiteRunnerProbe";

    public static IReadOnlyList<string> ProbeDirectories(IEnumerable<string> args, string? environment)
    {
        var dirs = new List<string>();
        foreach (var arg in args)
        {
            var lines = arg.StartsWith('@') && File.Exists(arg[1..]) ? File.ReadAllLines(arg[1..]) : [arg];
            foreach (var line in lines)
                if (line.StartsWith(ProbeKey + "=", StringComparison.Ordinal))
                    Add(dirs, line[(ProbeKey.Length + 1)..]);
        }
        foreach (var dir in (environment ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            Add(dirs, dir);
        return dirs;
    }

    static void Add(List<string> dirs, string dir)
    {
        dir = dir.Trim();
        if (dir.Length == 0) return;
        var full = Path.GetFullPath(dir);
        if (!dirs.Contains(full, StringComparer.Ordinal)) dirs.Add(full);
    }

    public static void Install(IReadOnlyList<string> probes) =>
        AssemblyLoadContext.Default.Resolving += (context, name) => Resolve(context, name, probes);

    static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name, IReadOnlyList<string> probes)
    {
        foreach (var dir in probes)
        {
            var candidate = Path.Combine(dir, name.Name + ".dll");
            if (File.Exists(candidate)) return context.LoadFromAssemblyPath(candidate);
        }
        return null;
    }

    public static bool IsUnresolved(Exception error, out string assembly)
    {
        assembly = error switch
        {
            FileNotFoundException f => f.FileName ?? f.Message,
            FileLoadException l => l.FileName ?? l.Message,
            _ => "",
        };
        return assembly.Length > 0;
    }

    public static string Unresolved(string assembly, IReadOnlyList<string> probes) =>
        "ApiLiteRunner : error PRECOMPILE006: cannot load " + assembly
        + "; probed " + (probes.Count == 0 ? "no directory" : string.Join(", ", probes))
        + ". The runner loads the compiler, Neemle.CSharpComposer, the json.lite emitter and the generator from the packages the build restored:"
        + " keep the Microsoft.CodeAnalysis.CSharp, Neemle.CSharpComposer and Neemle.JsonLite dependencies of Neemle.ApiLite restorable"
        + " (do not exclude their compile assets).";
}
