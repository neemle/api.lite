"""Round three instrumentation: what each opt-out and blanket excuse really lets through, what is created around
the check, and what the ASP.NET references change in two generator tests. Run on the host; nothing here is merged."""
import pathlib
import re
import sys

tree = pathlib.Path(sys.argv[1])
tests = tree / "tests"
support = tests / "Neemle.ApiLite.TestSupport"

(support / "QaProbe.cs").write_text(r'''
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class QaProbe
{
    private static string? Dir => Environment.GetEnvironmentVariable("QA_PROBE_DIR");

    private static string Caller()
    {
        foreach (var frame in new StackTrace().GetFrames())
        {
            var type = frame.GetMethod()?.DeclaringType;
            while (type?.DeclaringType is { } outer) type = outer;
            if (type?.Namespace?.StartsWith("Neemle", StringComparison.Ordinal) != true) continue;
            if (type.Name is "QaProbe" or "QaCreate" or "GeneratorCompileHarness") continue;
            return type.Name;
        }

        return "unknown";
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Regex.Replace(text, "[0-9a-fA-F]{32}", "GUID"))))[..20];

    private static string Source(Compilation compilation) =>
        string.Join("\n", compilation.SyntaxTrees.Select(t => t.ToString()));

    internal static void Write(string folder, string name, string content)
    {
        if (Dir is null) return;
        var path = Path.Combine(Dir, folder);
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

    private static string[] Errors(Compilation compilation) => compilation.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error)
        .Select(d => (d.Id + " " + d.GetMessage()).Replace('\n', ' '))
        .ToArray();

    private static bool Stj(string error) =>
        (error.StartsWith("CS0534", StringComparison.Ordinal) || error.StartsWith("CS7036", StringComparison.Ordinal))
        && error.Contains("JsonSerializerContext.", StringComparison.Ordinal);

    // Beside the harness's own check: which rule let each error through.
    internal static void Excused(Compilation fixture, GeneratorCompileHarness.Uncompilable? meant)
    {
        if (Dir is null) return;
        var errors = Errors(fixture);
        if (errors.Length == 0 && meant is null) return;
        var lines = new List<string> { "W\t" + (meant?.Why ?? "-") };
        foreach (var entry in meant?.Errors ?? []) lines.Add("E\t" + entry);
        foreach (var error in errors)
        {
            var named = meant?.Errors.FirstOrDefault(n => error.Contains(n, StringComparison.Ordinal));
            var rule = error.Contains("'Generated", StringComparison.Ordinal) ? "G"
                : Stj(error) ? "S" : named is not null ? "M\t" + named : "U";
            lines.Add("X\t" + error + "\t" + rule);
        }

        var caller = Caller();
        Write("excused", caller + "__" + Hash(Source(fixture) + meant?.Why), string.Join("\n", lines));
    }

    // A compilation made around the harness: nothing requires it to compile. Recorded, not refused.
    internal static void Direct(Compilation compilation)
    {
        if (Dir is null || !compilation.SyntaxTrees.Any()) return;
        var errors = Errors(compilation).Where(e => !e.Contains("'Generated", StringComparison.Ordinal) && !Stj(e))
            .ToArray();
        Write("direct", Caller() + "__" + Hash(Source(compilation)),
            errors.Length + "\n" + string.Join("\n", errors.Take(4)));
    }

    // The same generator run without ASP.NET, as the test made it before, written beside the run with it.
    internal static void Web(
        string test, string source, IIncrementalGenerator generator, Microsoft.CodeAnalysis.Diagnostics
            .AnalyzerConfigOptionsProvider options, string hint, string withText, IEnumerable<Diagnostic> withReports)
    {
        if (Dir is null) return;
        var old = CSharpCompilation.Create(
            "Bnd", [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            GeneratorCompileHarness.ShippedReferences(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, null, null, options)
            .RunGeneratorsAndUpdateCompilation(old, out var output, out var reports);
        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(hint, StringComparison.Ordinal)).Select(t => t.ToString()));
        var key = test + "__" + Hash(source + withText + text);
        Write("web", key + ".with", string.Join(",", withReports.Select(d => d.Id).Order()) + "\n" + withText);
        Write("web", key + ".without", string.Join(",", reports.Select(d => d.Id).Order()) + "\n" + text);
    }
}

internal static class QaCreate
{
    public static CSharpCompilation Create(
        string? assemblyName, IEnumerable<SyntaxTree>? syntaxTrees = null,
        IEnumerable<MetadataReference>? references = null, CSharpCompilationOptions? options = null)
    {
        var made = CSharpCompilation.Create(assemblyName, syntaxTrees?.ToArray(), references, options);
        QaProbe.Direct(made);
        return made;
    }
}
''')

harness = support / "GeneratorCompileHarness.cs"
text = harness.read_text(encoding="utf-8-sig")
anchor = "        if (Checked.TryGetValue(fixture, out _)) return;\n"
assert text.count(anchor) == 1
harness.write_text(text.replace(anchor, anchor + "        QaProbe.Excused(fixture, meant);\n"))

direct = []
for path in tests.rglob("*.cs"):
    if path.name in ("GeneratorCompileHarness.cs", "EndpointRuntimeHarness.cs", "QaProbe.cs") \
            or {"bin", "obj"} & set(path.parts):
        continue
    source = path.read_text(encoding="utf-8-sig")
    count = len(re.findall(r"\bCSharpCompilation\.Create\(", source))
    if count:
        direct.append((path.name, count))
        path.write_text(re.sub(r"\bCSharpCompilation\.Create\(", "QaCreate.Create(", source))
print("direct creation sites:", sum(c for _, c in direct), "in", len(direct), "files")

bindings = tests / "Neemle.ApiLite.UnitTests/ApiLiteBindingsTests.cs"
text = bindings.read_text(encoding="utf-8-sig")
old = "        return new Emitted(text, diagnostics);\n"
assert text.count(old) == 1
bindings.write_text(text.replace(old, """        QaProbe.Web("bindings", source, generator, new Provider(new Options(options ?? new())), hint, text,
            diagnostics);
""" + old))

review = tests / "Neemle.ApiLite.UnitTests/MalformedData/Sweep/ConfiguredMapReviewTests.cs"
text = review.read_text(encoding="utf-8-sig")
start = text.index("    private static string Endpoints(string mode)")
end = text.index('.Text("ApiLite.Endpoints.g.cs"));', start) + len('.Text("ApiLite.Endpoints.g.cs"));')
review.write_text(text[:start] + r'''    private static string Endpoints(string mode)
    {
        var options = new BuildProperties(new Dictionary<string, string> { ["build_property.ApiLiteJson"] = mode });
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Marked", Source, GeneratorCompileHarness.WebReferences()),
            options, new ApiGenerator());
        var code = run.Text("ApiLite.Endpoints.g.cs");
        QaProbe.Web("review-" + mode, Source, new ApiGenerator(), options, "ApiLite.Endpoints.g.cs", code,
            run.Diagnostics);
        return GeneratorCompileHarness.Flat(code);
    }''' + text[end:])
