using System.Globalization;

namespace CoverageGate;

internal static class Gate
{
    // The assemblies with code that ship. Neemle.ApiLite itself is the package project: it compiles no source file, so
    // it has nothing to cover and is not in the list.
    internal static readonly string[] Shipped =
        ["Neemle.ApiLite.Generator", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runner"];

    internal static int Usage()
    {
        Console.Error.WriteLine("usage: CoverageGate report|enforce <results-dir> | guard <repository> | selftest");
        return 2;
    }

    internal static int Run(bool enforce, string dir, TextWriter output)
    {
        // vstest keeps a copy of every report under a folder of its own (.../In/...): the copy is not counted twice.
        var files = Directory.GetFiles(dir, "coverage.cobertura.xml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}In{Path.DirectorySeparatorChar}")).ToArray();
        var measured = Cobertura.Measure(files);
        var failures = new List<string>();
        output.WriteLine($"coverage of {dir}: {files.Length} Cobertura file(s)");
        foreach (var name in Shipped) Row(name, measured.GetValueOrDefault(name), failures, output);
        foreach (var other in measured.Keys.Except(Shipped).Order(StringComparer.Ordinal))
            output.WriteLine($"  (not shipped, not gated) {other}");
        if (!enforce) return 0;
        foreach (var f in failures) output.WriteLine("GATE " + f);
        output.WriteLine(failures.Count == 0
            ? "PASS coverage gate: 100% everywhere" : $"FAIL coverage gate: {failures.Count}");
        return failures.Count == 0 ? 0 : 1;
    }

    static void Row(string name, Counts? c, List<string> failures, TextWriter output)
    {
        if (c is null)
        {
            output.WriteLine($"  {name,-28} absent: no coverage data");
            failures.Add($"{name}: no coverage data");
            return;
        }
        if (c.Lines == 0 || c.Methods == 0)
        {
            // A package with no line or no method holds no code: 0 of 0 reads as 100%, so it is refused by name.
            output.WriteLine($"  {name,-28} empty: {c.Lines} lines, {c.Methods} methods");
            failures.Add($"{name}: nothing measured ({c.Lines} lines, {c.Methods} methods)");
            return;
        }
        output.WriteLine($"  {name,-28} lines {Part(c.LinesHit, c.Lines)}  branches {Part(c.BranchesHit, c.Branches)}  "
            + $"methods {Part(c.MethodsHit, c.Methods)}");
        Check(name, "lines", c.LinesHit, c.Lines, failures);
        Check(name, "branches", c.BranchesHit, c.Branches, failures);
        Check(name, "methods", c.MethodsHit, c.Methods, failures);
    }

    static void Check(string name, string what, int hit, int valid, List<string> failures)
    {
        if (hit < valid) failures.Add($"{name}: {what} {hit}/{valid} ({Percent(hit, valid)})");
    }

    // The share of hit in valid. A share below 100 never prints as 100: digits are added until the text is not "100"
    // (29999 of 30000 is 99.997%, not 100%).
    static string Percent(int hit, int valid)
    {
        if (valid == 0 || hit >= valid) return "100%";
        var exact = 100.0 * hit / valid;
        for (var digits = 2; ; digits++)
        {
            var text = exact.ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
            if (text != "100" || digits == 12) return text + "%";
        }
    }

    static string Part(int hit, int valid) => $"{hit}/{valid} {Percent(hit, valid)}".PadRight(18);
}
