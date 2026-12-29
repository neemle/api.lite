using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

// A text compared byte for byte with a committed golden file of this folder. Nothing here rewrites a golden file: a
// mismatch writes the actual text beside the test assembly, and a golden is changed by committing that file.
internal static class GoldenFile
{
    private const int Before = 60;

    private const int Shown = 160;

    internal static void Matches(string name, string actual)
    {
        var golden = Path.Combine(
            LibraryTree.Root, "tests", "Neemle.ApiLite.UnitTests", "RestGoldens", name);
        var expected = File.Exists(golden) ? File.ReadAllBytes(golden) : [];
        var bytes = new UTF8Encoding(false).GetBytes(actual);
        if (Difference(expected, bytes) is not { } difference) return;

        var written = Path.Combine(AppContext.BaseDirectory, "RestGoldens.actual", name);
        Assert.Fail($"{name} differs from the committed golden file: {difference}\n{Kept(written, bytes)}");
    }

    // A failure to write the actual text is told beside the difference and never replaces it.
    private static string Kept(string file, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // Removed first: a link left at this path is dropped, never written through onto what it names.
            File.Delete(file);
            File.WriteAllBytes(file, bytes);
            return "The whole actual text is in " + file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "The actual text could not be written: " + e.Message;
        }
    }

    // Null when the bytes are equal, else the first differing line, its column and what both sides hold there.
    internal static string? Difference(byte[] expected, byte[] actual)
    {
        if (expected.AsSpan().SequenceEqual(actual)) return null;

        var golden = Encoding.UTF8.GetString(expected).Split('\n');
        var text = Encoding.UTF8.GetString(actual).Split('\n');
        var line = 0;
        while (line < golden.Length && line < text.Length && golden[line] == text[line]) line++;
        var was = line < golden.Length ? golden[line] : null;
        var now = line < text.Length ? text[line] : null;
        var column = 0;
        while (column < was?.Length && column < now?.Length && was[column] == now[column]) column++;
        return $"first difference at line {line + 1}, column {column + 1}\n"
            + $"golden: {Excerpt(was, column)}\nactual: {Excerpt(now, column)}";
    }

    private static string Excerpt(string? line, int column)
    {
        if (line is null) return "(no such line)";
        var start = Math.Max(0, column - Before);
        var length = Math.Min(Shown, line.Length - start);
        return "|" + line.Substring(start, length).Replace("\r", "\\r", StringComparison.Ordinal) + "|";
    }
}
