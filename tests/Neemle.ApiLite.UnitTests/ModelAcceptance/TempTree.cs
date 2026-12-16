namespace Neemle.ApiLite.Tests;

internal sealed class TempTree : IDisposable
{
    internal TempTree()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vocab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    internal string Path { get; }

    internal void Write(string relative, string text)
    {
        var file = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public void Dispose() => Directory.Delete(Path, true);
}
