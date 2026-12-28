using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The APIL-216 golden files, beside this source file. The comparison is of bytes; a mismatch names the first differing
// line and leaves the generated text under .dev-temp/golden-actual, where a change that is meant is taken from.
internal static class McpGoldenFile
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    internal static void Match(string name, string generated)
    {
        var golden = Path.Combine(
            LibraryTree.Root, "tests", "Neemle.ApiLite.UnitTests", "McpGeneratedGoldens", name);
        var expected = File.Exists(golden) ? File.ReadAllBytes(golden) : [];
        var actual = Utf8.GetBytes(generated);
        if (expected.AsSpan().SequenceEqual(actual)) return;

        var kept = Path.Combine(LibraryTree.Root, ".dev-temp", "golden-actual");
        Directory.CreateDirectory(kept);
        File.WriteAllBytes(Path.Combine(kept, name), actual);
        // Bytes that are not UTF-8 can decode to the text that was generated, which leaves no line to name.
        var difference = FirstDifference(Utf8.GetString(expected), generated)
            ?? "the bytes differ and the text does not";
        Assert.Fail($"{name}: {difference}\nthe generated text is in .dev-temp/golden-actual/{name}");
    }

    internal static string? FirstDifference(string golden, string generated)
    {
        if (string.Equals(golden, generated, StringComparison.Ordinal)) return null;
        var expected = golden.Split('\n');
        var actual = generated.Split('\n');
        var at = 0;
        while (at < expected.Length && at < actual.Length
               && string.Equals(expected[at], actual[at], StringComparison.Ordinal))
            at++;
        return $"first differing line: {at + 1}\n  golden:    {Line(expected, at)}\n  generated: {Line(actual, at)}";
    }

    // A published JSON text is one line. A line break after each ',', '{' and '[' outside a string gives a mismatch a
    // line to name; the text must have no line break of its own, so taking the breaks out gives its bytes back.
    internal static string Lined(string json)
    {
        Assert.DoesNotContain('\n', json);
        var lined = new StringBuilder(json.Length * 2);
        var quoted = false;
        var escaped = false;
        foreach (var ch in json)
        {
            lined.Append(ch);
            if (quoted)
            {
                if (escaped) escaped = false;
                else if (ch == '\\') escaped = true;
                else if (ch == '"') quoted = false;
            }
            else if (ch == '"') quoted = true;
            else if (ch is ',' or '{' or '[') lined.Append('\n');
        }

        return lined.ToString();
    }

    private static string Line(string[] lines, int at) => at < lines.Length ? $"\"{lines[at]}\"" : "(no such line)";
}
