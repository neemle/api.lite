"""Instruments one source tree for the APIL-213 QA probe. Run on the host; nothing here is merged."""
import pathlib
import sys

tree = pathlib.Path(sys.argv[1])
support = tree / "tests/Neemle.ApiLite.TestSupport"

(support / "QaProbe.cs").write_text(r'''
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Tests;

internal static class QaProbe
{
    private static readonly string[] Shared =
        ["QaProbe", "GeneratorCompileHarness", "GeneratedFixture", "RestJsonLite", "LiveModule", "AsTypedFixture"];

    private static string? Dir => Environment.GetEnvironmentVariable("QA_PROBE_DIR");

    private static string Caller()
    {
        foreach (var frame in new StackTrace().GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            while (type?.DeclaringType is { } outer) type = outer;
            if (type?.Namespace?.StartsWith("Neemle", StringComparison.Ordinal) != true) continue;
            if (!Shared.Contains(type.Name)) return type.Name;
        }

        return "unknown";
    }

    private static string Text(SyntaxTree tree)
    {
        var joined = string.Join(" ", tree.GetRoot().DescendantTokens(descendIntoTrivia: true).Select(t => t.Text));
        joined = Regex.Replace(joined, "[0-9a-fA-F]{32}", "GUID");
        return Regex.Replace(joined, "[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}", "GUID");
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24];

    private static void Once(string folder, string name, string content)
    {
        var path = Path.Combine(Dir!, folder);
        Directory.CreateDirectory(path);
        try
        {
            using var stream = new FileStream(Path.Combine(path, name), FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(content));
        }
        catch (IOException)
        {
        }
    }

    internal static void Fixture(IReadOnlyList<SyntaxTree> trees)
    {
        if (Dir is null || trees.Count == 0) return;
        var text = string.Join("\n", trees.Select(Text));
        Once("fx", Caller() + "__" + Hash(text), text);
    }

    // For the fixtures of the classes that splice a shared fragment: does what was generated compile at all.
    internal static void Output(CSharpCompilation input, Compilation output)
    {
        var classes = Environment.GetEnvironmentVariable("QA_SPLICE_CLASSES");
        if (Dir is null || classes is null) return;
        var caller = Caller();
        if (!classes.Split(',').Contains(caller)) return;
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var text = string.Join("\n", input.SyntaxTrees.Select(Text));
        Once("out", caller + "__" + Hash(text), errors.Count + "\n" + string.Join("\n",
            errors.Take(5).Select(d => d.Id + " " + d.GetMessage())));
    }
}
''')

harness = support / "GeneratorCompileHarness.cs"
text = harness.read_text(encoding="utf-8-sig")


def swap(old, new):
    global text
    assert text.count(old) == 1, old
    text = text.replace(old, new)


swap("""        bool nullable = true) =>
        CSharpCompilation.Create(
            assemblyName,
            trees,
            references,
            nullable
                ? new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                : new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
""", """        bool nullable = true)
    {
        var all = trees.ToArray();
        QaProbe.Fixture(all);
        return CSharpCompilation.Create(
            assemblyName,
            all,
            references,
            nullable
                ? new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                : new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
""")
swap("""        McpEmissionScan.Check(result);
        return new Outcome(output, diagnostics, result);""", """        McpEmissionScan.Check(result);
        QaProbe.Output(compilation, output);
        return new Outcome(output, diagnostics, result);""")
harness.write_text(text)

(tree / "tests/Neemle.ApiLite.UnitTests/QaHelpersProbeTests.cs").write_text(r'''
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// What the three consolidated production helpers answer and say, written out to be compared between base and head.
public sealed class QaHelpersProbeTests
{
    [Fact]
    public void Dump()
    {
        var dir = Environment.GetEnvironmentVariable("QA_PROBE_DIR");
        if (dir is null) return;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var runtime = typeof(McpArgs).Assembly;
        var array = typeof(McpArgs).GetMethod("NotAnArray", flags)!;
        var guids = runtime.GetType("Neemle.ApiLite.McpScalarReads")!.GetMethod("NotAGuidSet", flags)!;
        var lines = new List<string>();
        foreach (var kind in Enum.GetValues<JsonValueKind>())
        {
            lines.Add("array " + kind + " " + Said(() => array.Invoke(null, ["p.q", kind])));
            lines.Add("guids " + kind + " " + Said(() => guids.Invoke(null, ["ids", kind])));
        }

        string[] values =
        [
            "1", "1.5", "-0", "1e308", "1e400", "-1e400", "1e-400", "123456789012345678901234567890", "\"1\"",
            "\"\"", "null", "true", "[]", "{}",
        ];
        foreach (var value in values)
        {
            using var number = JsonDocument.Parse(value);
            lines.Add("representable " + value + " "
                + Said(() => McpArgumentValidation.Representable(number.RootElement)));
            using var holder = JsonDocument.Parse("{\"n\":" + value + "}");
            lines.Add("strict " + value + " " + Said(() =>
            {
                var answered = McpArgs.TryStrictNumericDouble(holder.RootElement, "n", out var read, out var error);
                return answered + " " + read.State + " " + read.Value?.ToString("R") + " " + error;
            }));
        }

        File.WriteAllLines(Path.Combine(dir, "helpers.txt"), lines);
    }

    private static string Said(Func<object?> call)
    {
        try
        {
            return call()?.ToString() ?? "null";
        }
        catch (Exception e)
        {
            return "threw " + (e.InnerException ?? e).GetType().Name;
        }
    }
}
''')
