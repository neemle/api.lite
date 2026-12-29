# THROWAWAY: MustCompile records what it would refuse instead of failing, so one run lists every such fixture.
import pathlib

path = pathlib.Path('tests/Neemle.ApiLite.TestSupport/GeneratorCompileHarness.cs')
text = path.read_text(encoding='utf-8-sig')
old = '        Assert.True(errors.Length == 0, "the fixture does not compile: " + string.Join(" | ", errors));\n'
new = '''        if (errors.Length > 0)
        {
            var frames = new System.Diagnostics.StackTrace(true).GetFrames()
                .Where(f => f.GetFileName() is { } n && !n.EndsWith("GeneratorCompileHarness.cs", StringComparison.Ordinal))
                .Take(6)
                .Select(f => System.IO.Path.GetFileName(f.GetFileName()) + ":" + f.GetFileLineNumber() + " "
                    + f.GetMethod()?.Name);
            var line = string.Join(" < ", frames) + " || " + errors.Length + " || "
                + string.Join(" ;; ", errors.Distinct().Take(6)).Replace("\\n", " ") + "\\n";
            lock (Checked) File.AppendAllText(Environment.GetEnvironmentVariable("QA_LOG")!, line);
        }

'''
assert text.count(old) == 1
path.write_text(text.replace(old, new))
