namespace Neemle.ApiLite.Tests;

internal static class LibraryTree
{
    private static readonly Lazy<string> Lazily = new(Resolve, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static string Root => Lazily.Value;

    internal static string Path(params string[] segments)
    {
        var candidate = System.IO.Path.Combine([Root, .. segments]);
        if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException("library source absent from the tree this run measured: " + candidate, candidate);
    }

    // Every file under the directory that matches the pattern and lies in no bin or obj folder below it.
    internal static IEnumerable<string> SourceFiles(string directory, string pattern = "*.cs") =>
        Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            .Where(file => !System.IO.Path.GetRelativePath(directory, file)
                .Split(System.IO.Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"));

    private static string Resolve()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(System.IO.Path.Combine(d.FullName, "src", "Neemle.ApiLite.Generator", "Neemle.ApiLite.Generator.csproj")))
                return d.FullName;
        throw new DirectoryNotFoundException("the library root (the folder holding src/Neemle.ApiLite.Generator) was not found above " + AppContext.BaseDirectory);
    }
}
