namespace CoverageGate;

// The self-test: Cobertura files written here, one per planted gap and one complete, through the same Run the stage
// uses. A complete file for every shipped assembly passes enforce; each planted gap fails it naming the gap.
internal static class GateSelfTest
{
    internal static int Run()
    {
        var bad = new List<string>();
        var dir = Directory.CreateTempSubdirectory("coverage-gate-").FullName;
        try
        {
            foreach (var (name, xml, expectExit, expectText) in Cases(Gate.Shipped))
                bad.AddRange(One(dir, name, xml, expectExit, expectText));
        }
        finally { Directory.Delete(dir, true); }
        foreach (var b in bad) Console.WriteLine("FAIL coverage gate self-test: " + b);
        if (bad.Count == 0)
            Console.WriteLine("PASS coverage gate self-test: a complete report accepted, 6 planted gaps refused");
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
        return
        [
            ("complete", Doc(all), 0, "PASS coverage gate"),
            ("an uncovered line", With(0, Package(n0, "0", "100% (2/2)", "1")), 1, $"{n0}: lines 1/2"),
            ("an uncovered branch", With(0, Package(n0, "1", "50% (1/2)", "1")), 1, $"{n0}: branches 1/2"),
            ("an uncovered method", With(0, Package(n0, "0", "100% (2/2)", "0")), 1, $"{n0}: methods 0/1"),
            ("an absent assembly", Doc(all.Skip(1).ToArray()), 1, $"{n0}: no coverage data"),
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
