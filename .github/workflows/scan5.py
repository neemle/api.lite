# THROWAWAY (APIL-213 D5). Record, do not fail: (1) what MustCompile would refuse; (2) every compilation a generator or
# analyzer is given that has errors and never passed MustCompile.
import pathlib
import re

harness = pathlib.Path('tests/Neemle.ApiLite.TestSupport/GeneratorCompileHarness.cs')
text = harness.read_text(encoding='utf-8-sig')

QA = '''    internal static string QaKey(Compilation c) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(string.Join("\\n", c.SyntaxTrees.Select(t => t.ToString())))))[..20];

    internal static string QaWho() => string.Join(" < ", new System.Diagnostics.StackTrace(true).GetFrames()
        .Where(f => f.GetMethod()?.DeclaringType?.Namespace?.StartsWith("Neemle.ApiLite.Tests") == true)
        .Where(f => f.GetMethod()!.DeclaringType!.Name != "GeneratorCompileHarness")
        .Take(4).Select(f => Path.GetFileName(f.GetFileName()) + ":" + f.GetFileLineNumber() + " " + f.GetMethod()!.Name));

    private static readonly object QaLock = new();

    internal static void QaWrite(string file, string line)
    {
        var dir = Environment.GetEnvironmentVariable("QA_DIR");
        if (dir is null) return;
        lock (QaLock) File.AppendAllText(Path.Combine(dir, file), line.Replace('\\n', ' ') + "\\n");
    }
'''

anchor = '        if (Checked.TryGetValue(fixture, out _)) return;\n'
assert text.count(anchor) == 1
text = text.replace(anchor, '        QaWrite("checked.txt", QaKey(fixture));\n' + anchor)
refusal = '        Assert.True(errors.Length == 0, "the fixture does not compile: " + string.Join(" | ", errors));\n'
assert text.count(refusal) == 1
record = ('        if (errors.Length > 0) QaWrite("must.txt", '
          'QaWho() + " || " + errors.Length + " || " + string.Join(" ;; ", errors.Distinct().Take(40)));\n')
text = text.replace(refusal, record)
at = text.index('    public static void MustCompile(')
harness.write_text(text[:at] + QA + '\n' + text[at:])

HOOK = '''#pragma warning disable
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class QaHook
{
    private static readonly object Lock = new();

    public static void Watch(IncrementalGeneratorInitializationContext context) =>
        context.RegisterSourceOutput(context.CompilationProvider, (_, compilation) => Record(compilation));

    public static void Record(Compilation c)
    {
        var dir = System.Environment.GetEnvironmentVariable("QA_DIR");
        if (dir is null) return;
        var errors = c.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage())
            .Where(e => !e.Contains("'Generated") && !((e.StartsWith("CS0534") || e.StartsWith("CS7036"))
                && e.Contains("JsonSerializerContext.")))
            .ToArray();
        if (errors.Length == 0) return;
        var key = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join("\\n", c.SyntaxTrees.Select(t => t.ToString())))))[..20];
        var who = string.Join(" < ", new System.Diagnostics.StackTrace(true).GetFrames()
            .Where(f => f.GetMethod()?.DeclaringType?.Namespace?.StartsWith("Neemle.ApiLite.Tests") == true)
            .Take(5).Select(f => System.IO.Path.GetFileName(f.GetFileName()) + ":" + f.GetFileLineNumber()
                + " " + f.GetMethod().Name));
        var line = key + " || " + who + " || " + errors.Length + " || " + string.Join(" ;; ", errors.Take(4));
        lock (Lock) System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "seen.txt"), line.Replace('\\n', ' ') + "\\n");
    }
}
'''

generator = pathlib.Path('src/Neemle.ApiLite.Generator')
(generator / 'QaHook.cs').write_text(HOOK)

hooked = 0
for path in generator.glob('*.cs'):
    body = path.read_text(encoding='utf-8-sig')
    body, n = re.subn(r'(public void Initialize\(IncrementalGeneratorInitializationContext context\)\s*\n    \{\n)',
                      r'\1        QaHook.Watch(context);\n', body)
    body, m = re.subn(r'(public override void Initialize\(AnalysisContext context\)\s*\n    \{\n)',
                      r'\1        context.RegisterCompilationAction(c => QaHook.Record(c.Compilation));\n', body)
    if n + m:
        path.write_text(body)
        hooked += n + m
print('hooked', hooked, 'entry points')
assert hooked == 8, hooked
