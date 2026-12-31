using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

// The runner's output directory: it holds the files of the last run and nothing else, and an unchanged file keeps its
// timestamp.
internal static class OutputTree
{
    public static void Write(string outDir, IReadOnlyList<(string Path, SourceText Text)> files)
    {
        Directory.CreateDirectory(outDir);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, text) in files)
        {
            keep.Add(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = Serialize(text);
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            File.WriteAllBytes(path, bytes);
        }
        Prune(outDir, keep);
    }

    static void Prune(string outDir, HashSet<string> keep)
    {
        foreach (var file in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
            if (!keep.Contains(file)) File.Delete(file);
        foreach (var d in Directory.GetDirectories(outDir, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
    }

    static byte[] Serialize(SourceText text)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, text.Encoding!, 1024, leaveOpen: true))
            text.Write(writer);
        return stream.ToArray();
    }
}
