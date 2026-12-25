#:property PublishAot=false
#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
using System.Text.RegularExpressions;
using System.Xml.Linq;

// What is not covered, per class: the work list of a coverage stage (APIL-20 P5, section 702.1). The next test has to
// reach what this prints; the verdict is the gate's (scripts/CoverageGate), never this script's.
//
//   dotnet scripts/CoverageGaps.cs <results-dir>   per class of every package of the stage's Cobertura files: the
//                                                  uncovered methods, the uncovered lines (ranges) and the lines
//                                                  with a branch that is not taken, each line named by its file;
//                                                  then one row per source file, the covered ones included, with
//                                                  its lines, branches and methods hit of valid
//   dotnet scripts/CoverageGaps.cs selftest        plants a partial class whose two files have the SAME line number,
//                                                  one covered and one not, and checks that the gap is named
//
// Lines, branches and methods are merged over the files the way the gate merges them: a line by the file it is in and
// its number, so a covered line 5 of one part of a partial class never hides an uncovered line 5 of another part; a
// branch by its method too, so the branches of two methods on one line are counted apart.
if (args.Length == 1 && args[0] == "selftest") return CoverageGaps.SelfTest(Console.Out);
if (args.Length == 1) return CoverageGaps.Run(args[0], Console.Out);
Console.Error.WriteLine("usage: CoverageGaps.cs <results-dir> | selftest");
return 2;

internal static class CoverageGaps
{
    internal static int Run(string dir, TextWriter output)
    {
        // vstest keeps a copy of every report under a folder of its own (.../In/...): the copy is not counted twice.
        var files = Directory.GetFiles(dir, "coverage.cobertura.xml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}In{Path.DirectorySeparatorChar}")).ToArray();
        var classes = new SortedDictionary<string, Gaps>(StringComparer.Ordinal);
        var sources = new SortedDictionary<string, Gaps>(StringComparer.Ordinal);
        foreach (var file in files)
            foreach (var cls in XDocument.Load(file).Descendants("class"))
            {
                var package = (string)cls.Ancestors("package").First().Attribute("name")!;
                var key = $"{package} {(string)cls.Attribute("name")!}";
                (classes.TryGetValue(key, out var gaps) ? gaps : classes[key] = new Gaps()).Add(cls, "");
                // By file, two classes of one file may both have a method of one name: the class is part of its key.
                var source = (string?)cls.Attribute("filename") ?? "";
                (sources.TryGetValue(source, out var held) ? held : sources[source] = new Gaps()).Add(cls, key + " ");
            }

        foreach (var (name, gaps) in classes.Where(c => c.Value.HasGap)) gaps.Print(name, output);
        output.WriteLine($"{classes.Count(c => c.Value.HasGap)} of {classes.Count} classes have a gap");
        foreach (var (source, counted) in sources) output.WriteLine($"file {source}: {counted.Counts()}");
        return 0;
    }

    // Two files of one partial class, the same line number in both: a covered line 5 of A.cs, and an uncovered line 5
    // and a half-taken branch of B.cs. The gaps of B.cs have to be named with their file, and A.cs has none.
    internal static int SelfTest(TextWriter output)
    {
        var dir = Directory.CreateTempSubdirectory("coverage-gaps-").FullName;
        var text = new StringWriter();
        try
        {
            File.WriteAllText(Path.Combine(dir, "coverage.cobertura.xml"), PartialClass);
            Run(dir, text);
        }
        finally { Directory.Delete(dir, true); }

        var said = text.ToString();
        var bad = new[]
        {
            "P.Partial (A.cs, B.cs): lines 3/4, branches 3/4, methods 3/3", "lines: B.cs: 5", "branches: B.cs:6(1/2)",
            "1 of 1 classes have a gap", "file A.cs: lines 1/1, branches 0/0, methods 1/1",
            "file B.cs: lines 2/3, branches 3/4, methods 2/2",
        }.Where(expected => !said.Contains(expected, StringComparison.Ordinal))
            .Select(expected => $"the output does not say '{expected}'").ToList();
        if (said.Contains("A.cs:5", StringComparison.Ordinal)) bad.Add("the covered line 5 of A.cs is named as a gap");
        foreach (var b in bad) output.WriteLine("FAIL coverage gaps self-test: " + b);
        output.WriteLine(bad.Count == 0
            ? "PASS coverage gaps self-test: the gaps of the second file of a partial class are named"
            : said);
        return bad.Count == 0 ? 0 : 1;
    }

    private const string PartialClass =
        "<coverage><packages><package name=\"P\"><classes>"
        + "<class name=\"P.Partial\" filename=\"A.cs\"><methods><method name=\"A\" signature=\"()\"><lines>"
        + "<line number=\"5\" hits=\"1\" /></lines></method></methods></class>"
        + "<class name=\"P.Partial\" filename=\"B.cs\"><methods><method name=\"B\" signature=\"()\"><lines>"
        + "<line number=\"5\" hits=\"0\" /><line number=\"6\" hits=\"1\" branch=\"True\" "
        + "condition-coverage=\"50% (1/2)\" /></lines></method>"
        + "<method name=\"C\" signature=\"()\"><lines><line number=\"6\" hits=\"1\" branch=\"True\" "
        + "condition-coverage=\"100% (2/2)\" /><line number=\"7\" hits=\"1\" /></lines></method>"
        + "</methods></class></classes></package></packages></coverage>";

    // One class (the same name in every file of a partial class) over all the files that hold a part of it.
    private sealed class Gaps
    {
        private readonly SortedSet<string> files = new(StringComparer.Ordinal);
        private readonly Dictionary<(string File, int Line), int> lines = [];
        private readonly Dictionary<(string File, int Line, string Method), (int Hit, int Valid)> branches = [];
        private readonly Dictionary<string, bool> methods = [];

        internal bool HasGap => methods.Values.Any(c => !c) || lines.Values.Any(h => h == 0)
            || branches.Values.Any(b => b.Hit < b.Valid);

        internal void Add(XElement cls, string owner)
        {
            var file = (string?)cls.Attribute("filename") ?? "";
            files.Add(file);
            foreach (var method in cls.Descendants("method"))
            {
                var key = $"{owner}{(string)method.Attribute("name")!}{(string?)method.Attribute("signature")}";
                var covered = false;
                foreach (var line in method.Descendants("line"))
                {
                    var number = (int)line.Attribute("number")!;
                    var at = (file, number);
                    var hits = (int)line.Attribute("hits")!;
                    lines[at] = Math.Max(lines.GetValueOrDefault(at), hits);
                    covered |= hits > 0;
                    AddBranch((file, number, key), (string?)line.Attribute("condition-coverage"));
                }

                methods[key] = methods.GetValueOrDefault(key) | covered;
            }
        }

        private void AddBranch((string File, int Line, string Method) at, string? text)
        {
            var match = Regex.Match(text ?? "", @"\((\d+)/(\d+)\)");
            if (!match.Success) return;
            var now = (Hit: int.Parse(match.Groups[1].Value), Valid: int.Parse(match.Groups[2].Value));
            var before = branches.GetValueOrDefault(at);
            branches[at] = (Math.Max(before.Hit, now.Hit), Math.Max(before.Valid, now.Valid));
        }

        internal string Counts() => $"lines {lines.Values.Count(h => h > 0)}/{lines.Count}, "
            + $"branches {branches.Values.Sum(b => b.Hit)}/{branches.Values.Sum(b => b.Valid)}, "
            + $"methods {methods.Values.Count(c => c)}/{methods.Count}";

        internal void Print(string name, TextWriter output)
        {
            output.WriteLine($"{name} ({string.Join(", ", files)}): {Counts()}");
            var uncovered = methods.Where(m => !m.Value).Select(m => m.Key).ToList();
            if (uncovered.Count > 0) output.WriteLine("    methods: " + string.Join(" ; ", uncovered));
            var missing = lines.Where(l => l.Value == 0).Select(l => l.Key).Order().ToList();
            if (missing.Count > 0) output.WriteLine("    lines: " + Ranges(missing));
            var partial = branches.Where(b => b.Value.Hit < b.Value.Valid).OrderBy(b => b.Key)
                .Select(b => $"{b.Key.File}:{b.Key.Line}({b.Value.Hit}/{b.Value.Valid})").ToList();
            if (partial.Count > 0) output.WriteLine("    branches: " + string.Join(" ", partial));
        }

        // The lines of each file as runs of consecutive numbers: B.cs: 5, 9-12.
        private static string Ranges(List<(string File, int Line)> at) =>
            string.Join("; ", at.GroupBy(x => x.File).Select(g => $"{g.Key}: {Runs(g.Select(x => x.Line).ToList())}"));

        private static string Runs(List<int> numbers)
        {
            var parts = new List<string>();
            for (var i = 0; i < numbers.Count;)
            {
                var j = i;
                while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1) j++;
                parts.Add(j == i ? $"{numbers[i]}" : $"{numbers[i]}-{numbers[j]}");
                i = j + 1;
            }

            return string.Join(", ", parts);
        }
    }
}
