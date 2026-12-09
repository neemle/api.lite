using System.Text;
using System.Text.Json;
using Xunit.Sdk;

namespace Neemle.ApiLite.Tests;

public static class GoldenJson
{
    private const int SnippetBytes = 24;

    public static void AssertByteExact(string golden, byte[] actual) =>
        Compare("byte-exact", Encoding.UTF8.GetBytes(golden), actual);

    public static void AssertByteExact(string golden, string actual) =>
        AssertByteExact(golden, Encoding.UTF8.GetBytes(actual));

    public static void AssertSemanticEqual(string golden, string actual) =>
        Compare("semantic (whitespace ignored)", Canonical(golden), Canonical(actual));

    private static byte[] Canonical(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) document.RootElement.WriteTo(writer);
        return buffer.ToArray();
    }

    private static void Compare(string kind, byte[] expected, byte[] actual)
    {
        var offset = expected.AsSpan().CommonPrefixLength(actual);
        if (offset == expected.Length && offset == actual.Length) return;
        throw new XunitException(
            $"{kind} JSON comparison failed: first differing byte offset {offset} "
            + $"(expected {expected.Length} bytes, actual {actual.Length} bytes); "
            + $"expected from there: \"{Snippet(expected, offset)}\"; "
            + $"actual from there: \"{Snippet(actual, offset)}\"");
    }

    private static string Snippet(byte[] bytes, int offset) =>
        Encoding.UTF8.GetString(bytes, offset, Math.Min(SnippetBytes, bytes.Length - offset))
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
}
