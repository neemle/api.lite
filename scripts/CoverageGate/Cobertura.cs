using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CoverageGate;

// Reads the Cobertura files of a stage into the counts per assembly (package).
//
// What one count is:
//   a line    one source line of a file, covered when any method on it ran (a line two methods share is one line);
//   a branch  one condition of one jump of one METHOD on one line: the branches of two methods that share a source
//             line are counted for each method, so a half-covered branch cannot hide behind a covered one of the
//             other method (the same method and line in two files take the larger hit count);
//   a method  one class, name and signature, covered when any of its lines ran.
internal static class Cobertura
{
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
                var own = $"{key}:{(string)line.Attribute("number")!}";
                var before = b.GetValueOrDefault(own);
                b[own] = (Math.Max(before.Hit, c.Hit), Math.Max(before.Valid, c.Valid));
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
