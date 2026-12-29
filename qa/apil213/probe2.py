"""Round two instrumentation of one source tree. Run on the host; nothing here is merged.

scan  : record every fixture with an MCP host whose input does not compile, and the classes that splice a fragment.
throw : fail any compilation whose source holds the broken-fragment marker.
"""
import pathlib
import sys

tree = pathlib.Path(sys.argv[1])
mode = sys.argv[2]
support = tree / "tests/Neemle.ApiLite.TestSupport"

SCAN = r'''
    private static void QaScan(Compilation compilation, IReadOnlyList<SyntaxTree> trees)
    {
        var dir = Environment.GetEnvironmentVariable("QA_PROBE_DIR");
        if (dir is null) return;
        var text = string.Join("\n", trees.Select(t => t.ToString()));
        if (!text.Contains("McpToolHost", StringComparison.Ordinal)) return;
        var caller = "unknown";
        foreach (var frame in new System.Diagnostics.StackTrace().GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            while (type?.DeclaringType is { } outer) type = outer;
            if (type?.Namespace?.StartsWith("Neemle", StringComparison.Ordinal) != true) continue;
            if (type.Name is "GeneratorCompileHarness" or "GeneratedFixture" or "RestJsonLite" or "LiveModule"
                or "AsTypedFixture") continue;
            caller = type.Name;
            break;
        }

        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(
                text, "[0-9a-fA-F]{32}", "GUID"))))[..20];
        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error
                && !d.GetMessage().Contains("'Generated", StringComparison.Ordinal))
            .ToArray();
        var body = errors.Length + "\n" + string.Join("\n",
            errors.Take(4).Select(d => d.Id + " " + d.GetMessage()));
        var folder = Path.Combine(dir, "in");
        Directory.CreateDirectory(folder);
        try
        {
            using var stream = new FileStream(Path.Combine(folder, caller + "__" + key), FileMode.CreateNew);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(body));
        }
        catch (IOException)
        {
        }
    }
'''

harness = support / "GeneratorCompileHarness.cs"
text = harness.read_text(encoding="utf-8-sig")


def swap(old, new):
    global text
    assert text.count(old) == 1, old
    text = text.replace(old, new)


OLD = """        bool nullable = true) =>
        CSharpCompilation.Create(
            assemblyName,
            trees,
            references,
            nullable
                ? new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                : new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
"""
CREATE = """        var made = CSharpCompilation.Create(
            assemblyName,
            all,
            references,
            nullable
                ? new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                : new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
"""
if mode == "scan":
    before, after = "", "        QaScan(made, all);\n"
else:
    before = """        if (all.Any(t => t.ToString().Contains("UndefinedFragmentType", StringComparison.Ordinal)))
            throw new InvalidOperationException("QA: a broken fragment was compiled");
"""
    after = ""
swap(OLD, """        bool nullable = true)
    {
        var all = trees.ToArray();
""" + before + CREATE + after + """        return made;
    }
""")
if mode == "scan":
    swap("    public static SyntaxTree Parse(", SCAN.lstrip("\n") + "\n    public static SyntaxTree Parse(")
harness.write_text(text)
