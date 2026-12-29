using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-51: the documentation agrees with the release-tracking file and with itself. Documentation text only: the tests
// read the repository's own files (the root comes from LibraryTree) and write nothing and open no socket.
//   - every row of AnalyzerReleases.Unshipped.md has a row in docs/diagnostics.md with the same id, severity and Notes
//     (and category, when the page has a Category column; it has none today), and the page has no other row;
//   - the "are warnings" sentence of docs/diagnostics.md lists exactly the Warning rows;
//   - no diagnostic id appears twice, in the release file or in the page's table;
//   - every relative markdown link of README.md and docs/*.md resolves to a file and, where it has one, an anchor.
[Trait("Layer", "Unit")]
public sealed class DocsAgreementTests
{
    private sealed record Row(string Id, string Category, string Severity, string Notes);

    private static string[] UnshippedLines() =>
        File.ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"));

    // Every line that starts (after whitespace) with APILITE is a row and must parse into id | category | severity |
    // notes: a row that is indented or malformed is a failure, never skipped.
    private static List<Row> UnshippedRows()
    {
        var rows = new List<Row>();
        foreach (var line in UnshippedLines().Where(l => Regex.IsMatch(l, @"^\s*APILITE")))
        {
            var cells = line.Split('|', 4).Select(c => c.Trim()).ToArray();
            Assert.True(
                cells.Length == 4 && Regex.IsMatch(cells[0], @"^APILITE\d{3}$") && cells[1].Length > 0
                    && cells[2] is "Error" or "Warning" && cells[3].Length > 0,
                "AnalyzerReleases.Unshipped.md has a line that is not 'APILITEnnn | category | severity | notes': "
                + line);
            rows.Add(new Row(cells[0], cells[1], cells[2], cells[3]));
        }
        return rows;
    }

    // The rows of the page's first table, by the names of its columns: Id, Severity, "What it reports" and, if the
    // page has one, Category.
    private static List<Row> PageRows()
    {
        // Only a table that renders as a table: outside fenced code and HTML comments, with its separator row directly
        // under the header.
        var lines = Unfenced(File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md")))
            .Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var start = Array.FindIndex(lines, l => l.StartsWith("| Id |", StringComparison.Ordinal));
        Assert.True(start >= 0, "docs/diagnostics.md has no table whose first column is Id");
        string[] Cells(string line) => [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];
        var header = Cells(lines[start]);
        Assert.True(
            start + 1 < lines.Length
                && Regex.IsMatch(lines[start + 1], @"^\s*\|?(\s*:?-{3,}:?\s*\|)+(\s*:?-{3,}:?\s*)?$")
                && Cells(lines[start + 1]).Length == header.Length,
            "the row under the Id header of docs/diagnostics.md is not a table separator row with one cell per "
            + "header cell");
        int Column(params string[] names) => Array.FindIndex(header, h => names.Contains(h));
        var (id, category, severity, notes) = (Column("Id"), Column("Category"), Column("Severity"),
            Column("What it reports", "Notes"));
        Assert.True(id >= 0 && severity >= 0 && notes >= 0, "the table lacks an Id, Severity or Notes column");
        var rows = new List<Row>();
        foreach (var line in lines.Skip(start + 2).TakeWhile(l => l.TrimStart().StartsWith('|')))
        {
            var cells = Cells(line);
            rows.Add(new Row(
                cells[id].Trim('`'), category >= 0 ? cells[category] : "", cells[severity], cells[notes]));
        }
        return rows;
    }

    [Fact(DisplayName = "every release-file row has a row in docs/diagnostics.md with the same id, severity and Notes")]
    public void The_page_agrees_with_the_release_file()
    {
        var page = PageRows();
        var problems = new List<string>();
        foreach (var row in UnshippedRows())
        {
            var found = page.Where(p => p.Id == row.Id).ToList();
            if (found.Count == 0) { problems.Add($"{row.Id}: no row in docs/diagnostics.md"); continue; }
            var shown = found[0];
            if (shown.Severity != row.Severity)
                problems.Add($"{row.Id}: the page says {shown.Severity}, the release file {row.Severity}");
            if (shown.Category.Length > 0 && shown.Category != row.Category)
                problems.Add($"{row.Id}: the page says category {shown.Category}, the release file {row.Category}");
            if (shown.Notes != row.Notes)
                problems.Add($"{row.Id}: the Notes differ:\n  page:    {shown.Notes}\n  release: {row.Notes}");
        }
        var known = UnshippedRows().Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(
            page.Where(p => !known.Contains(p.Id)).Select(p => $"{p.Id}: a page row with no release row"));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact(DisplayName = "the are-warnings sentence of docs/diagnostics.md lists exactly the Warning rows")]
    public void The_warnings_sentence_lists_the_warning_rows()
    {
        var text = GeneratorCompileHarness.Flat(File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md")));
        var sentence = Regex.Match(
            text, @"((?:`APILITE\d{3}`(?:, | and )?)+) are warnings\b[^.]*?; every other one is an error");
        Assert.True(sentence.Success, "docs/diagnostics.md has no sentence 'X, Y and Z are warnings; every other one "
            + "is an error'");
        var listed = Regex.Matches(sentence.Groups[1].Value, @"APILITE\d{3}").Select(m => m.Value)
            .Order(StringComparer.Ordinal).ToArray();
        var rows = UnshippedRows();
        var warnings = rows.Where(r => r.Severity == "Warning").Select(r => r.Id)
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(warnings, listed);
        Assert.All(rows.Where(r => r.Severity != "Warning"), r => Assert.Equal("Error", r.Severity));
        Assert.NotEmpty(warnings);
    }

    [Fact(DisplayName = "no diagnostic id appears twice in the release file or in the page's table")]
    public void No_id_appears_twice()
    {
        var problems = new List<string>();
        foreach (var (where, ids) in new[]
                 {
                     ("AnalyzerReleases.Unshipped.md", UnshippedRows().Select(r => r.Id)),
                     ("docs/diagnostics.md", PageRows().Select(r => r.Id)),
                 })
            problems.AddRange(ids.GroupBy(i => i).Where(g => g.Count() > 1)
                .Select(g => $"{g.Key} appears {g.Count()} times in {where}"));
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // GitHub's anchors: the heading without markup, lower-cased, punctuation removed, spaces as hyphens; a repeated
    // heading gets -1, -2, ...
    private static HashSet<string> Anchors(string markdown)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Unfenced(markdown).Split('\n'))
        {
            var heading = Regex.Match(line, @"^#{1,6} +(.+?) *#* *$");
            if (!heading.Success) continue;
            var text = Regex.Replace(heading.Groups[1].Value, @"\[([^\]]*)\]\([^)]*\)", "$1");
            var slug = Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{N}_\- ]", "").Replace(' ', '-');
            var candidate = slug;
            for (var suffix = 1; !anchors.Add(candidate); suffix++) candidate = $"{slug}-{suffix}";
        }
        return anchors;
    }

    // The text outside fenced code: a fence opens with three or more backticks or tildes after at most three spaces and
    // closes with the same character, at least as many times, alone on a line.
    // HTML comments (also over several lines) are removed first: a heading or link in one is not rendered.
    private static string Unfenced(string markdown)
    {
        var kept = new List<string>();
        (char Mark, int Length)? open = null;
        foreach (var line in Regex.Replace(markdown, @"<!--.*?-->", "", RegexOptions.Singleline).Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (open is { } fence)
            {
                var close = Regex.Match(text, @"^ {0,3}(`{3,}|~{3,})\s*$");
                if (close.Success && close.Groups[1].Value[0] == fence.Mark
                    && close.Groups[1].Value.Length >= fence.Length)
                    open = null;
                continue;
            }
            var start = Regex.Match(text, @"^ {0,3}(`{3,}|~{3,})(.*)$");
            if (start.Success && !(start.Groups[1].Value[0] == '`' && start.Groups[2].Value.Contains('`')))
            {
                open = (start.Groups[1].Value[0], start.Groups[1].Value.Length);
                continue;
            }
            kept.Add(text);
        }
        return string.Join('\n', kept);
    }

    // The destinations of a text's links: inline [t](dest "title") and [t](<dest>), and reference definitions
    // [name]: dest, with the angle brackets of a destination taken off.
    private static IEnumerable<string> Destinations(string prose)
    {
        foreach (Match link in Regex.Matches(
                     prose,
                     "!?\\[(?:[^\\[\\]]|\\[[^\\]]*\\])*\\]"
                     + "\\(\\s*(?:<([^>]*)>|([^)\\s]+))(?:\\s+(?:\"[^\"]*\"|'[^']*'))?\\s*\\)"))
            yield return link.Groups[1].Success ? link.Groups[1].Value : link.Groups[2].Value;
        foreach (Match definition in Regex.Matches(
                     prose, @"^ {0,3}\[[^\]]+\]:\s*(?:<([^>]*)>|(\S+))", RegexOptions.Multiline))
            yield return definition.Groups[1].Success ? definition.Groups[1].Value : definition.Groups[2].Value;
    }

    // A reference label as markdown compares it: case-folded, whitespace collapsed.
    private static string Label(string label) => GeneratorCompileHarness.Flat(label.Trim()).ToLowerInvariant();

    // The reference links a text uses, [text][label] and the collapsed [label][], that have no definition [label]: dest
    // (without one the page shows the raw text).
    private static IEnumerable<string> UndefinedReferences(string prose)
    {
        var defined = Regex.Matches(prose, @"^ {0,3}\[([^\]]+)\]:", RegexOptions.Multiline)
            .Select(m => Label(m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        foreach (Match use in Regex.Matches(prose, @"\[((?:[^\[\]]|\[[^\]]*\])*)\]\[([^\]]*)\]"))
        {
            var label = use.Groups[2].Value.Trim().Length > 0 ? use.Groups[2].Value : use.Groups[1].Value;
            if (!defined.Contains(Label(label))) yield return use.Value;
        }
    }

    [Fact(DisplayName = "every relative markdown link of README.md and docs/*.md resolves to a file and its anchor")]
    public void Relative_links_resolve()
    {
        var root = LibraryTree.Root;
        var files = new[] { Path.Combine(root, "README.md") }
            .Concat(Directory.GetFiles(Path.Combine(root, "docs"), "*.md")).Order(StringComparer.Ordinal).ToArray();
        var problems = new List<string>();
        var checkedLinks = 0;
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var prose = Regex.Replace(Unfenced(text), @"`[^`\n]*`", "");
            problems.AddRange(UndefinedReferences(prose).Select(use =>
                $"{Path.GetRelativePath(root, file)}: the reference link '{use}' has no definition"));
            foreach (var target in Destinations(prose))
            {
                if (Regex.IsMatch(target, @"^[A-Za-z][A-Za-z0-9+.\-]*:")) continue;
                var hash = target.IndexOf('#');
                var (path, anchor) = hash < 0 ? (target, "") : (target[..hash], target[(hash + 1)..]);
                var shown = Path.GetRelativePath(root, file);
                checkedLinks++;
                var resolved = path.Length == 0
                    ? file
                    : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, path));
                if (!File.Exists(resolved) && !Directory.Exists(resolved))
                {
                    problems.Add($"{shown}: the link '{target}' names no file");
                    continue;
                }
                if (anchor.Length > 0 && resolved.EndsWith(".md", StringComparison.Ordinal)
                    && !Anchors(File.ReadAllText(resolved)).Contains(anchor))
                    problems.Add($"{shown}: the link '{target}' names no heading of "
                        + Path.GetRelativePath(root, resolved));
            }
        }
        Assert.True(checkedLinks > 0, "no relative link was found, so the check would pass on nothing");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
