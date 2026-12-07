#:property PublishAot=false
#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// The coverage gate of a test stage (APIL-15, section 702.1): 100% of lines, branches and methods of every shipped
// assembly, measured by the stage's own test run (coverlet.collector writes Cobertura into the stage's results folder).
//
//   dotnet scripts/CoverageGate.cs enforce  <results-dir>   the table per assembly, exit 1 below 100% of lines,
//                                                           branches or methods of any assembly, or for an absent one
//                                                           (a stage runs this by default, APIL-20 P5)
//   dotnet scripts/CoverageGate.cs report   <results-dir>   the same table, exit 0: an iteration aid, never a verdict
//   dotnet scripts/CoverageGate.cs gaps     <results-dir>   per class of every shipped assembly: the uncovered methods,
//                                                           the uncovered lines (ranges) and the lines with a branch
//                                                           that is not taken, what the next test has to reach
//   dotnet scripts/CoverageGate.cs selftest                 plants gaps in Cobertura files it writes (a line, a branch,
//                                                           a method or the whole report of each assembly in turn) and
//                                                           checks that enforce refuses each one and accepts a complete
//                                                           one
//
// Only compiler-generated code is left out of the measurement (coverlet's defaults: Obsolete, GeneratedCode and
// CompilerGenerated attributes); any [ExcludeFromCodeCoverage] in src is a waiver of its own.
if (args.Length < 1) return Gate.Usage();
return args[0] switch
{
    "selftest" => GateSelfTest.Run(),
    "report" or "enforce" when args.Length == 2 => Gate.Run(args[0] == "enforce", args[1], Console.Out),
    "gaps" when args.Length == 2 => GateGaps.Run(args[1], Console.Out),
    _ => Gate.Usage(),
};

internal sealed record Counts(int Lines, int LinesHit, int Branches, int BranchesHit, int Methods, int MethodsHit);

internal static class Gate
{
    // The assemblies with code that ship. Neemle.ApiLite itself is the package project: it compiles no source file, so
    // it has nothing to cover and is not in the list.
    internal static readonly string[] Shipped =
        ["Neemle.ApiLite.Generator", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runner"];

    internal static int Usage()
    {
        Console.Error.WriteLine("usage: CoverageGate.cs enforce|report|gaps <results-dir> | selftest");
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

// The self-test: Cobertura files written here, one per planted gap and one complete, through the same Run the stage
// uses. A complete file for every shipped assembly passes enforce; each planted gap fails it naming the gap, in each
// shipped assembly in turn, so a gate that looked at the first one only would not pass.
internal static class GateSelfTest
{
    internal static int Run()
    {
        var bad = new List<string>();
        var dir = Directory.CreateTempSubdirectory("coverage-gate-").FullName;
        var cases = Cases(Gate.Shipped);
        try
        {
            foreach (var (name, xml, expectExit, expectText) in cases)
                bad.AddRange(One(dir, name, xml, expectExit, expectText));
        }
        finally { Directory.Delete(dir, true); }
        foreach (var b in bad) Console.WriteLine("FAIL coverage gate self-test: " + b);
        if (bad.Count == 0)
            Console.WriteLine(
                $"PASS coverage gate self-test: a complete report accepted, {cases.Length - 1} planted gaps refused");
        return bad.Count == 0 ? 0 : 1;
    }

    static List<string> One(string root, string name, string xml, int expectExit, string expectText)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(dir, "coverage.cobertura.xml"), xml);
        var output = new StringWriter();
        var exit = Gate.Run(true, dir, output);
        var bad = new List<string>();
        if (exit != expectExit) bad.Add($"{name}: exit {exit}, expected {expectExit}");
        if (!output.ToString().Contains(expectText, StringComparison.Ordinal))
            bad.Add($"{name}: the output does not say '{expectText}'");
        return bad;
    }

    static (string Name, string Xml, int Exit, string Text)[] Cases(string[] shipped)
    {
        var all = shipped.Select(n => Package(n, "1", "100% (2/2)", "1")).ToArray();
        string With(int i, string replacement) => Doc(all.Select((p, k) => k == i ? replacement : p).ToArray());
        var n0 = shipped[0];
        var perAssembly = shipped.SelectMany((n, i) => new (string, string, int, string)[]
        {
            ($"{n}: an uncovered line", With(i, Package(n, "0", "100% (2/2)", "1")), 1, $"{n}: lines 1/2"),
            ($"{n}: an uncovered branch", With(i, Package(n, "1", "50% (1/2)", "1")), 1, $"{n}: branches 1/2"),
            ($"{n}: an uncovered method", With(i, Package(n, "0", "100% (2/2)", "0")), 1, $"{n}: methods 0/1"),
            ($"{n}: absent", Doc(all.Where((_, k) => k != i).ToArray()), 1, $"{n}: no coverage data"),
        });
        return
        [
            ("complete", Doc(all), 0, "PASS coverage gate"),
            .. perAssembly,
            ("no report at all", "<coverage><packages /></coverage>", 1, "no coverage data"),
            ("a second method that is not run", With(0, Package(n0, "1", "100% (2/2)", "1", true)), 1,
                $"{n0}: methods 1/2"),
        ];
    }

    static string Doc(string[] packages) => "<coverage><packages>" + string.Concat(packages) + "</packages></coverage>";

    static string Package(string name, string hits, string condition, string methodHits, bool extraMethod = false) =>
        $"<package name=\"{name}\"><classes><class name=\"{name}.C\" filename=\"C.cs\"><methods>"
        + $"<method name=\"M\" signature=\"()\"><lines><line number=\"1\" hits=\"{hits}\" branch=\"True\" "
        + $"condition-coverage=\"{condition}\" /><line number=\"2\" hits=\"{methodHits}\" /></lines></method>"
        + (extraMethod ? "<method name=\"N\" signature=\"()\"><lines><line number=\"9\" hits=\"0\" />"
            + "</lines></method>" : "")
        + "</methods></class></classes></package>";
}

// What is not covered, per class: the work list of a coverage package. Merged over the files like Gate.Measure.
internal static class GateGaps
{
    internal static int Run(string dir, TextWriter output)
    {
        var files = Directory.GetFiles(dir, "coverage.cobertura.xml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}In{Path.DirectorySeparatorChar}")).ToArray();
        var classes = new SortedDictionary<string, ClassGaps>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var cls in XDocument.Load(file).Descendants("class"))
            {
                var package = (string)cls.Ancestors("package").First().Attribute("name")!;
                var key = $"{package} {(string)cls.Attribute("name")!}";
                (classes.TryGetValue(key, out var gaps) ? gaps : classes[key] = new ClassGaps(cls)).Add(cls);
            }

        foreach (var (name, gaps) in classes.Where(c => c.Value.HasGap)) gaps.Print(name, output);
        output.WriteLine($"{classes.Count(c => c.Value.HasGap)} of {classes.Count} classes have a gap");
        return 0;
    }
}

internal sealed class ClassGaps(XElement first)
{
    private readonly string file = (string?)first.Attribute("filename") ?? "";
    private readonly Dictionary<int, int> lines = [];
    private readonly Dictionary<int, (int Hit, int Valid)> branches = [];
    private readonly Dictionary<string, bool> methods = [];

    internal bool HasGap => methods.Values.Any(c => !c) || lines.Values.Any(h => h == 0)
        || branches.Values.Any(b => b.Hit < b.Valid);

    internal void Add(XElement cls)
    {
        foreach (var method in cls.Descendants("method"))
        {
            var key = $"{(string)method.Attribute("name")!}{(string?)method.Attribute("signature")}";
            var covered = false;
            foreach (var line in method.Descendants("line"))
            {
                var number = (int)line.Attribute("number")!;
                var hits = (int)line.Attribute("hits")!;
                lines[number] = Math.Max(lines.GetValueOrDefault(number), hits);
                covered |= hits > 0;
                AddBranch(number, (string?)line.Attribute("condition-coverage"));
            }

            methods[key] = methods.GetValueOrDefault(key) | covered;
        }
    }

    private void AddBranch(int number, string? text)
    {
        var match = Regex.Match(text ?? "", @"\((\d+)/(\d+)\)");
        if (!match.Success) return;
        var now = (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
        var before = branches.GetValueOrDefault(number);
        branches[number] = (Math.Max(before.Hit, now.Item1), Math.Max(before.Valid, now.Item2));
    }

    internal void Print(string name, TextWriter output)
    {
        output.WriteLine($"{name} ({file}): lines {lines.Values.Count(h => h > 0)}/{lines.Count}, "
            + $"branches {branches.Values.Sum(b => b.Hit)}/{branches.Values.Sum(b => b.Valid)}, "
            + $"methods {methods.Values.Count(c => c)}/{methods.Count}");
        var uncovered = methods.Where(m => !m.Value).Select(m => m.Key).ToList();
        if (uncovered.Count > 0) output.WriteLine("    methods: " + string.Join(" ; ", uncovered));
        var missing = lines.Where(l => l.Value == 0).Select(l => l.Key).Order().ToList();
        if (missing.Count > 0) output.WriteLine("    lines: " + Ranges(missing));
        var partial = branches.Where(b => b.Value.Hit < b.Value.Valid).OrderBy(b => b.Key)
            .Select(b => $"{b.Key}({b.Value.Hit}/{b.Value.Valid})").ToList();
        if (partial.Count > 0) output.WriteLine("    branches: " + string.Join(" ", partial));
    }

    private static string Ranges(List<int> numbers)
    {
        var parts = new List<string>();
        for (var i = 0; i < numbers.Count;)
        {
            var j = i;
            while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1) j++;
            parts.Add(j == i ? $"{numbers[i]}" : $"{numbers[i]}-{numbers[j]}");
            i = j + 1;
        }

        return string.Join(",", parts);
    }
}
