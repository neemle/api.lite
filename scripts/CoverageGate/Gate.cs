using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CoverageGate;

internal static class Gate
{
    // The assemblies with code that ship. Neemle.ApiLite itself is the package project: it compiles no source file, so
    // it has nothing to cover and is not in the list.
    internal static readonly string[] Shipped =
        ["Neemle.ApiLite.Generator", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runner"];

    internal static int Usage()
    {
        Console.Error.WriteLine("usage: CoverageGate report|enforce <results-dir> | selftest");
        return 2;
    }

    internal static int Run(bool enforce, string dir, TextWriter output)
    {
        // vstest keeps a copy of every report under a folder of its own (.../In/...): the copy is not counted twice.
        var files = Directory.GetFiles(dir, "coverage.cobertura.xml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}In{Path.DirectorySeparatorChar}")).ToArray();
        var measured = Measure(files);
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

    static string Percent(int hit, int valid) =>
        valid == 0 ? "100%" : (100.0 * hit / valid).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    static string Part(int hit, int valid) => $"{hit}/{valid} {Percent(hit, valid)}".PadRight(18);

    // The counts per assembly, merged over the files by the key of each line, branch condition and method.
    internal static Dictionary<string, Counts> Measure(string[] files)
    {
        var lines = new Dictionary<string, Dictionary<string, int>>();
        var branches = new Dictionary<string, Dictionary<string, (int Hit, int Valid)>>();
        var methods = new Dictionary<string, Dictionary<string, bool>>();
        foreach (var file in files)
            foreach (var package in XDocument.Load(file).Descendants("package"))
                Merge((string)package.Attribute("name")!, package, lines, branches, methods);
        return lines.Keys.Union(methods.Keys).ToDictionary(n => n, n => Summed(
            lines.GetValueOrDefault(n) ?? [], branches.GetValueOrDefault(n) ?? [], methods.GetValueOrDefault(n) ?? []));
    }

    static void Merge(string name, XElement package, Dictionary<string, Dictionary<string, int>> lines,
        Dictionary<string, Dictionary<string, (int Hit, int Valid)>> branches,
        Dictionary<string, Dictionary<string, bool>> methods)
    {
        var l = lines.GetValueOrDefault(name) ?? (lines[name] = []);
        var b = branches.GetValueOrDefault(name) ?? (branches[name] = []);
        var m = methods.GetValueOrDefault(name) ?? (methods[name] = []);
        foreach (var cls in package.Descendants("class"))
            foreach (var method in cls.Descendants("method"))
                One(cls, method, l, b, m);
    }

    static void One(XElement cls, XElement method, Dictionary<string, int> l,
        Dictionary<string, (int Hit, int Valid)> b, Dictionary<string, bool> m)
    {
        var file = (string?)cls.Attribute("filename") ?? "";
        var key = $"{(string)cls.Attribute("name")!}|{(string)method.Attribute("name")!}"
            + $"|{(string?)method.Attribute("signature")}";
        var covered = false;
        foreach (var line in method.Descendants("line"))
        {
            var at = $"{file}:{(string)line.Attribute("number")!}";
            var hits = (int)line.Attribute("hits")!;
            l[at] = Math.Max(l.GetValueOrDefault(at), hits);
            covered |= hits > 0;
            if (Condition((string?)line.Attribute("condition-coverage")) is { } c)
            {
                var before = b.GetValueOrDefault(at);
                b[at] = (Math.Max(before.Hit, c.Hit), Math.Max(before.Valid, c.Valid));
            }
        }
        m[key] = m.GetValueOrDefault(key) | covered;
    }

    // "50% (1/2)" is one hit of two conditions.
    static (int Hit, int Valid)? Condition(string? text)
    {
        var match = Regex.Match(text ?? "", @"\((\d+)/(\d+)\)");
        return match.Success ? (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value)) : null;
    }

    static Counts Summed(Dictionary<string, int> lines, Dictionary<string, (int Hit, int Valid)> branches,
        Dictionary<string, bool> methods) =>
        new(lines.Count, lines.Values.Count(h => h > 0), branches.Values.Sum(x => x.Valid),
            branches.Values.Sum(x => x.Hit), methods.Count, methods.Values.Count(c => c));
}
